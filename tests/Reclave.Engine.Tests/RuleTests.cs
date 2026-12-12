using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Rules of docs/architecture.md §Слои и сборки that the compiler does not check.</summary>
public partial class RuleTests
{
    private static readonly Assembly[] Runtime =
    [
        typeof(ObjectCore).Assembly,
        typeof(ServerWorld).Assembly,
        typeof(ClientWorld).Assembly,
        typeof(ModelClasses).Assembly,
        typeof(GameServerClasses).Assembly,
        typeof(GameClientClasses).Assembly,
    ];

    // Static readonly fields of these types cannot change; everything else static could.
    private static readonly Type[] Immutable =
    [
        typeof(string), typeof(ImmutableArray<>), typeof(FrozenSet<>), typeof(FrozenDictionary<,>),
    ];

    // Which of our assemblies each one may use (docs/architecture.md §Слои и сборки, rules 1–3): the
    // sides meet only in Engine and Game and through the protocol, the transport belongs to the
    // engine's sides alone, the transport and the protocol know nothing of ours. Names drop the
    // common prefix.
    private static readonly (Assembly Assembly, string[] Allowed)[] Layers =
    [
        (typeof(Formats.Registry.RegistryNode).Assembly, []),
        (typeof(Transport.IConnection).Assembly, []),
        (typeof(Transport.LiteNetLib.LiteNetLibListener).Assembly, ["Transport"]),
        (typeof(Protocol.NetWriter).Assembly, []),
        (typeof(ObjectCore).Assembly, ["Formats", "Protocol"]),
        (typeof(ServerWorld).Assembly, ["Formats", "Protocol", "Engine", "Transport"]),
        (typeof(ClientWorld).Assembly, ["Formats", "Protocol", "Engine", "Transport"]),
        (typeof(ModelClasses).Assembly, ["Formats", "Protocol", "Engine"]),
        (typeof(GameServerClasses).Assembly, ["Formats", "Protocol", "Engine", "Engine.Server", "Game"]),
        (typeof(GameClientClasses).Assembly, ["Formats", "Protocol", "Engine", "Engine.Client", "Game"]),

        // Diagnostics observe both sides like the host does, but stay MonoGame-free.
        (typeof(Reclave.Diagnostics.MeasurementEnvironment).Assembly, ["Engine", "Engine.Client", "Engine.Server", "Formats", "Game", "Game.Client", "Game.Server", "Protocol"]),
        // Product video decoding shells to FFmpeg behind pooled queues, never on the simulation tick.
        (typeof(Reclave.Media.BinkDecoder).Assembly, ["Formats"]),

        // The client's MonoGame backend knows the client core, never the game's classes or the server.
        (typeof(Rendering.SceneRenderer).Assembly, ["Formats", "Protocol", "Engine", "Engine.Client"]),

        // The client's sound knows the formats and the client core; Engine only for the
        // replicated SoundEvent DTO in ISoundOutput.Play, never for the simulation core.
        (typeof(Audio.SoundSystem).Assembly, ["Formats", "Engine", "Engine.Client"]),

        // The host wires everything together: every other layer is fair game here.
        (typeof(Desktop.DesktopGame).Assembly, ["Audio", "Diagnostics", "Engine", "Engine.Client", "Engine.Server", "Formats", "Game", "Game.Client", "Game.Server", "Media", "Protocol", "Rendering", "Transport", "Transport.LiteNetLib"]),

        // The dedicated server (#25) is a host without a client: the server's side and UDP; Game.Client
        // only for its schema-hash constant, which the compiler copies in - no client code runs there.
        (typeof(Reclave.Server.DedicatedServer).Assembly, ["Engine", "Engine.Server", "Formats", "Game", "Game.Client", "Game.Server", "Protocol", "Transport", "Transport.LiteNetLib"]),
    ];

    // The hosts: the game's and the dedicated server; no layer references them.
    private static readonly string[] Hosts = ["reclave", "reclave-server"];

    /// <summary>Rule 4: no static state that a server and a client of one process would share behind the protocol's back — the shared formats and protocol included.</summary>
    [Fact]
    public void RuntimeAssembliesHaveNoMutableStatics() =>
        Assert.Empty(MutableStatics(Runtime.Concat([typeof(Protocol.NetWriter).Assembly, typeof(Formats.Registry.RegistryNode).Assembly]).SelectMany(assembly => assembly.GetTypes())).Select(field => $"{field.DeclaringType!.FullName}.{field.Name}"));

    /// <summary>
    /// Rule 4 for the client's assemblies and the transport (ReviewV12 T12-6): the game and its tests may have
    /// several of each in one process. A readonly array of plain values is a table there, and passes.
    /// </summary>
    [Fact]
    public void ClientAssembliesHaveNoMutableStatics() =>
        AssertNone(MutableStatics(new[]
            {
                typeof(Transport.IConnection).Assembly, typeof(Transport.LiteNetLib.LiteNetLibListener).Assembly, typeof(Audio.SoundSystem).Assembly,
                typeof(Rendering.SceneRenderer).Assembly, typeof(Reclave.Media.BinkDecoder).Assembly, typeof(Reclave.Diagnostics.MeasurementEnvironment).Assembly,
            }.SelectMany(assembly => assembly.GetTypes())
                .Where(type => !IsCoverageTracker(type) && !type.IsDefined(typeof(System.CodeDom.Compiler.GeneratedCodeAttribute))), arrays: true)
            .Select(field => $"{field.DeclaringType!.FullName}.{field.Name}").Except(ClientStaticExcuses));

    private static readonly string[] ClientStaticExcuses =
    [
        // Filled where it is declared and only read: a table of names, and the layout of a vertex.
        "Reclave.Diagnostics.AiRandomTrace.Sites",
        "Reclave.Rendering.LayerVertex.VertexDeclaration",
        // What is loaded once a process: the libraries the process has asked for.
        "Reclave.Rendering.SdlLibrary.Registered",
        // What is computed from a model, kept as long as the model itself; the same for whoever asks.
        "Reclave.Rendering.Wallmarks.Bounds",
        "Reclave.Rendering.Wallmarks.Curved",
    ];

    /// <summary>The check sees the fields the compiler puts behind static auto-properties and events, and lets constant structs be.</summary>
    [Fact]
    public void MutableStaticsIncludeAutoPropertiesAndEvents() =>
        Assert.Equal(new HashSet<Type> { typeof(int), typeof(Action), typeof(ImmutableArray<List<int>>), typeof(FrozenDictionary<string, List<int>>) }, MutableStatics([typeof(StaticsSample)]).Select(field => field.FieldType).ToHashSet());

    /// <summary>The check looks through the immutable collections: a list inside them is still shared state.</summary>
    [Fact]
    public void MutableStaticsSeesThroughImmutableCollections() =>
        Assert.Equal(new HashSet<string> { "<Counter>k__BackingField", "Changed", "BadNumbers", "BadLookup" }, MutableStatics([typeof(StaticsSample)]).Select(field => field.Name).ToHashSet());

    /// <summary>Rules 1–3: each runtime assembly uses only the layers it may; only the MonoGame backend, the sound and the host may use MonoGame.</summary>
    [Fact]
    public void AssembliesReferenceOnlyTheirLayers()
    {
        var offenders = new List<string>();
        foreach (var (assembly, allowed) in Layers)
        {
            foreach (var name in assembly.GetReferencedAssemblies().Select(reference => reference.Name!))
            {
                if (IsForbiddenReference(name, allowed))
                {
                    offenders.Add($"{assembly.GetName().Name} → {name}");
                }
            }
        }

        Assert.Empty(offenders);
        var monoGameFree = Layers.Select(layer => layer.Assembly).Where(assembly =>
            assembly != typeof(Rendering.SceneRenderer).Assembly
            && assembly != typeof(Audio.SoundSystem).Assembly
            && assembly != typeof(Desktop.DesktopGame).Assembly);
        Assert.All(monoGameFree, assembly => Assert.False(UsesMonoGame(assembly.GetReferencedAssemblies().Select(name => name.Name!))));
    }

    private const string ProductPrefix = "Reclave.";

    // The matching rules 1-3 stand on: our assemblies against the allowed list, anything else ignored.
    internal static bool IsForbiddenReference(string reference, string[] allowed) =>
        reference.StartsWith(ProductPrefix, StringComparison.Ordinal)
        && !allowed.Contains(reference[ProductPrefix.Length..], StringComparer.Ordinal);

    internal static bool UsesMonoGame(IEnumerable<string> referenced) =>
        referenced.Any(name => name.StartsWith("MonoGame", StringComparison.Ordinal));

    /// <summary>Self-check: the layer matcher flags a forbidden Audio reference to Engine.Server and lets shared libraries and foreign assemblies pass.</summary>
    [Fact]
    public void LayerMatcherFlagsForbiddenReferences()
    {
        Assert.True(IsForbiddenReference("Reclave.Engine.Server", ["Formats", "Engine.Client"]));
        Assert.False(IsForbiddenReference("Reclave.Formats", ["Formats", "Engine.Client"]));
        Assert.False(IsForbiddenReference("MonoGame.Framework", ["Formats"]));
        Assert.True(UsesMonoGame(["MonoGame.Framework"]));
        Assert.False(UsesMonoGame(["Reclave.Formats"]));
    }

    /// <summary>
    /// Protocol 6: every assembly whose code decides bytes on the wire — [Replicated] structs,
    /// [WireFormat] declarations — has a schema hash, and it folds into the two the hosts combine
    /// (<see cref="Schema"/>), so no wire format stays out of Hello.
    /// </summary>
    [Fact]
    public void EveryWireFormatIsInTheSchemaHash()
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var combined = new[] { typeof(GameServerClasses).Assembly, typeof(GameClientClasses).Assembly };
        var folded = combined.SelectMany(Below).Concat(combined).Select(assembly => assembly.GetName().Name).ToHashSet(StringComparer.Ordinal);
        var ours = Runtime.Concat([typeof(Protocol.NetWriter).Assembly, typeof(Transport.IConnection).Assembly, typeof(Formats.Registry.RegistryNode).Assembly]);
        var wire = ours
            .Where(assembly => assembly.GetTypes().Any(type =>
                type.IsDefined(typeof(ReplicatedAttribute)) || type.IsDefined(typeof(Protocol.WireFormatAttribute))
                || type.GetMethods(Members).Any(method => method.IsDefined(typeof(Protocol.WireFormatAttribute)))))
            .Select(assembly => assembly.GetName().Name!)
            .ToList();
        Assert.Equal(["Reclave.Engine", "Reclave.Engine.Client", "Reclave.Engine.Server", "Reclave.Game", "Reclave.Game.Client", "Reclave.Game.Server", "Reclave.Protocol"], wire.Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        Assert.All(wire, name => Assert.Contains(name, folded));
        Assert.All(ours.Where(assembly => wire.Contains(assembly.GetName().Name!)), assembly => Assert.NotNull(assembly.GetType(assembly.GetName().Name + ".WireSchema")));
        Assert.NotEqual(Game.Server.WireSchema.Hash, Game.Client.WireSchema.Hash);
        Assert.NotEqual(0UL, Schema);
    }

    /// <summary>The schema hash the hosts say in Hello: the server's side and the client's.</summary>
    internal static ulong Schema => Protocol.SchemaHash.Combine(Game.Server.WireSchema.Hash, Game.Client.WireSchema.Hash);

    /// <summary>
    /// ReviewV3 E-1: the replicated core is exactly the client's CWObject_CoreData — a server-only
    /// flag (WantsImpactData) must never slip into the wire schema again.
    /// </summary>
    [Fact]
    public void ObjectCoreCarriesOnlyClientFields()
    {
        var names = typeof(ObjectCore).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(field => !field.IsInitOnly)
            .Select(field => field.Name.StartsWith('<')
                ? field.Name.Substring(1, field.Name.IndexOf('>') - 1)
                : field.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(
            [
                "Anim0", "Anim1", "Anim2", "AnimationTick", "Collision",
                "Data0", "Data1", "Data2", "Data3", "Data4", "Data5", "Data6", "Data7",
                "Elasticity", "ExcludeObject", "Flags", "Friction", "Intersection",
                "MediumMask", "Model0", "Model1", "Model2", "Parent", "PhysicsFlags",
                "Position", "Primitive", "PrimitiveModel",
                "PrimitiveOffsetX", "PrimitiveOffsetY", "PrimitiveOffsetZ",
                "PrimitiveSizeX", "PrimitiveSizeY", "PrimitiveSizeZ",
                "Rotation", "RotationAxis", "RotationSpeed", "Sound0", "Sound1", "StepSize", "Velocity",
            ],
            names);
    }

    [Fact]
    public void EveryOriginalClassIsKnown()
    {
        // The count only grows: server classes are added, never removed. The floor keeps an
        // accidental deletion loud, and the Distinct below proves the floor is not padded.
        Assert.True(GameServerClasses.Original.Length >= 132, $"Expected at least 132 original classes, got {GameServerClasses.Original.Length}.");
        Assert.Equal(GameServerClasses.Original.Length, GameServerClasses.Original.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var registry = new ServerClassRegistry();
        GameServerClasses.Register(registry);
        Assert.All(ModelClasses.Names, name => Assert.True(registry.IsImplemented(name)));
        Assert.False(registry.Contains("func_door"));
    }

    [Fact]
    public void GroundItemsUseTheGroundItemClient()
    {
        var registry = new ClientClassRegistry();
        GameClientClasses.Register(registry);
        Assert.IsType<GroundItemClient>(registry.Find("Item"));
    }

    /// <summary>The Layers table states its own rules: the host takes every other layer, the formats take none, the sound takes no simulation beyond the replicated DTO.</summary>
    [Fact]
    public void LayersTableStatesItsOwnRules()
    {
        var desktop = Layers.First(layer => ShortName(layer.Assembly) == "reclave").Allowed;
        Assert.All(Layers.Select(layer => ShortName(layer.Assembly)).Where(name => !Hosts.Contains(name)), name => Assert.Contains(name, desktop));
        Assert.All(Layers, layer => Assert.Empty(layer.Allowed.Intersect(Hosts)));
        Assert.Empty(Layers.First(layer => ShortName(layer.Assembly) == "Formats").Allowed);
        Assert.Subset(new HashSet<string>(["Formats", "Engine", "Engine.Client"]), new HashSet<string>(Layers.First(layer => ShortName(layer.Assembly) == "Audio").Allowed));
    }

    /// <summary>Every project the NativeAOT player exe ships opts into AOT analysis on plain builds, not only at publish.</summary>
    [Fact]
    public void TrimmableLayersOptIntoAotAnalysis()
    {
        // ReviewV3 I-4: Diagnostics rode into the player exe without the flag; a fixed project
        // list would miss the next one. The Desktop's runtime graph carries the rule instead.
        // ReviewV6 #281: the graph and the flags come from MSBuild itself, see Evaluate.
        var graph = PlayerGraph.Value;
        var desktop = graph[0];
        var libraries = graph.Skip(1).ToList();
        // ReviewV6 #280, #290: compared both ways - a graph that lost an assembly fails,
        // and so does a new one, which ships with the exe and joins this list on purpose.
        string[] expected = ["Reclave.Audio.csproj", "Reclave.Diagnostics.csproj", "Reclave.Engine.Client.csproj", "Reclave.Engine.Server.csproj", "Reclave.Engine.csproj", "Reclave.Formats.csproj", "Reclave.Game.Client.csproj", "Reclave.Game.Server.csproj", "Reclave.Game.csproj", "Reclave.Media.csproj", "Reclave.Protocol.csproj", "Reclave.Rendering.csproj", "Reclave.Transport.LiteNetLib.csproj", "Reclave.Transport.csproj"];
        Assert.Equal(expected, libraries.Select(project => Path.GetFileName(project.Path)).Order(StringComparer.Ordinal));
        // ProjectReferencesFollowLayers still reads project text: a construct that text
        // cannot show (an Import, a ProjectReference without Include) must fail here.
        var unknown = graph.SelectMany(project => UnknownProjectConstructs(LoadProject(project.Path)).Select(text => $"{Path.GetFileName(project.Path)}: {text}")).ToList();
        Assert.Empty(unknown);
        Assert.Empty(libraries.Where(project => !OptsIntoAotAnalysis(project)).Select(project => Path.GetFileName(project.Path)));
        Assert.True(AnalyzersOn(desktop), "the exe's analyzers are off");
        Assert.True(IsTrue(desktop, "PublishAot"), "the exe does not publish with NativeAOT");
    }

    /// <summary>ReviewV4 I4-4: the player exe must not globally suppress trim/AOT rollups
    /// (IL2104/IL3053) - ILLink/ILC fold every referenced assembly's warnings into those codes, so a
    /// global NoWarn would also hide our own assemblies and void the clean-publish claim.</summary>
    [Fact]
    public void PublishSurfacesOurTrimWarnings()
    {
        // ReviewV9 I9-4: every project the exe ships, every trim/AOT code, and the codes kept as plain
        // warnings too — NoWarn IL2026 or WarningsNotAsErrors IL3050 used to pass.
        var graph = PlayerGraph.Value;
        foreach (var project in graph)
        {
            var name = Path.GetFileName(project.Path);
            Assert.True(TrimSuppressions(project).Length == 0, $"{name} silences {string.Join(", ", TrimSuppressions(project))}");
            Assert.True(TrimToleration(project, exe: project == graph[0]).Length == 0, $"{name} keeps {string.Join(", ", TrimToleration(project, exe: project == graph[0]))} as warnings");
            Assert.True(IsTrue(project, "TreatWarningsAsErrors"), $"{name} does not treat warnings as errors");
        }

        // The exe is what the publish command in docs/history.md sees, with its conditions.
        var release = Evaluate(DesktopProject(), "Configuration=Release", "RuntimeIdentifier=win-x64");
        Assert.Empty(TrimSuppressions(release));
        Assert.Empty(TrimToleration(release, exe: true));
    }

    // Tested through a fixture in EvaluationSeesWhatProjectTextHides, not on the live tree alone.
    internal static bool IsTrue(EvaluatedProject project, string property) =>
        string.Equals(project.Properties[property], "true", StringComparison.OrdinalIgnoreCase);

    internal static bool AnalyzersOn(EvaluatedProject project) =>
        IsTrue(project, "EnableAotAnalyzer") && IsTrue(project, "EnableTrimAnalyzer");

    internal static bool OptsIntoAotAnalysis(EvaluatedProject project) =>
        IsTrue(project, "IsAotCompatible") && AnalyzersOn(project);

    // NoWarn takes semicolons and commas alike. ReviewV9 I9-4: every trim (IL2xxx) and AOT (IL3xxx)
    // code, not only the rollups IL2104/IL3053.
    internal static string[] TrimSuppressions(EvaluatedProject project) => TrimCodes(project, "NoWarn");

    // MonoGame's rollups, which publish cannot avoid (Reclave.Desktop.csproj); the exe alone may keep
    // them as plain warnings, and nobody any other trim or AOT code.
    private static readonly string[] ToleratedRollups = ["IL2104", "IL3053"];

    internal static string[] TrimToleration(EvaluatedProject project, bool exe) =>
        [.. TrimCodes(project, "WarningsNotAsErrors").Where(code => !exe || !ToleratedRollups.Contains(code, StringComparer.OrdinalIgnoreCase))];

    private static string[] TrimCodes(EvaluatedProject project, string property) =>
        [.. project.Properties.GetValueOrDefault(property, "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(IsTrimCode)];

    // IL2121 («an UnconditionalSuppressMessage that suppresses nothing») is the SDK's own default
    // NoWarn (Microsoft.NET.ILLink.targets): a redundant suppression, not a trim hazard.
    private static bool IsTrimCode(string code) =>
        code.Length == 6 && code.StartsWith("IL", StringComparison.OrdinalIgnoreCase) && code[2] is '2' or '3' && code[2..].All(char.IsAsciiDigit)
        && !code.Equals("IL2121", StringComparison.OrdinalIgnoreCase);

    /// <summary>What MSBuild makes of a project: its properties and the references that ship.</summary>
    internal sealed record EvaluatedProject(string Path, IReadOnlyDictionary<string, string> Properties, IReadOnlyList<string> References);

    private static readonly string[] EvaluatedProperties = ["IsAotCompatible", "EnableAotAnalyzer", "EnableTrimAnalyzer", "PublishAot", "NoWarn", "WarningsNotAsErrors", "TreatWarningsAsErrors"];

    // The player exe first, then its runtime closure. Both rules above read it, once.
    private static readonly Lazy<List<EvaluatedProject>> PlayerGraph = new(() => RuntimeGraph(DesktopProject()));

    private static string DesktopProject() =>
        Path.Combine(RepositoryRoot(), "src", "Reclave.Desktop", "Reclave.Desktop.csproj");

    // A project and everything it ships, a level at a time; each level evaluates in parallel.
    internal static List<EvaluatedProject> RuntimeGraph(string project)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { project };
        var graph = new List<EvaluatedProject>();
        List<string> level = [project];
        while (level.Count > 0)
        {
            var evaluated = level.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(path => Evaluate(path)).ToList();
            graph.AddRange(evaluated);
            level = [.. evaluated.SelectMany(item => item.References).Where(seen.Add)];
        }

        return graph;
    }

    /// <summary>ReviewV6 #281: MSBuild's own evaluation of a project, global properties given as
    /// Name=Value. The rules used to read the project text, and a reader of that text can only
    /// chase MSBuild: imports through properties, Choose, values built from other properties,
    /// conditions, import order and Directory.Build.rsp all went past it. Not covered: what a
    /// Target changes while building, which evaluation does not run.</summary>
    internal static EvaluatedProject Evaluate(string project, params string[] globalProperties)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(project)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("msbuild");
        start.ArgumentList.Add(project);
        start.ArgumentList.Add("-nologo");
        start.ArgumentList.Add("-getItem:ProjectReference");
        foreach (var property in EvaluatedProperties) { start.ArgumentList.Add("-getProperty:" + property); }
        foreach (var property in globalProperties) { start.ArgumentList.Add("-p:" + property); }
        // A test host under `dotnet test` inherits the build's MSBuild paths, and they would
        // pin this evaluation to that build's SDK instead of the one global.json asks for.
        foreach (var name in start.Environment.Keys.Where(name => name.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(name);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(true);
            throw new TimeoutException($"dotnet msbuild {project} ran for two minutes");
        }

        Assert.True(process.ExitCode == 0, $"dotnet msbuild {project}: exit {process.ExitCode}\n{output.Result}\n{error.Result}");
        using var json = JsonDocument.Parse(output.Result);
        var properties = json.RootElement.GetProperty("Properties").EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.GetString() ?? "", StringComparer.OrdinalIgnoreCase);
        List<string> references = [];
        if (json.RootElement.GetProperty("Items").TryGetProperty("ProjectReference", out var items))
        {
            foreach (var item in items.EnumerateArray())
            {
                // Build-time analyzers are not runtime dependencies.
                if (item.TryGetProperty("OutputItemType", out var type) && type.GetString() == "Analyzer") { continue; }
                references.Add(item.GetProperty("FullPath").GetString()!);
            }
        }

        return new EvaluatedProject(project, properties, references);
    }

    /// <summary>ReviewV3 I-5: a product assembly declares types only in its own namespace.</summary>
    [Fact]
    public void ProductNamespacesMatchTheirAssembly()
    {
        Assert.Empty(ProductNamespaceOffenders(RepositoryRoot()));
    }

    /// <summary>Self-check (ReviewV6 #289, #250 rest): the namespace scan sees the tools top and the longer-name rule.</summary>
    [Fact]
    public void NamespaceScanSeesEveryTopAndTheAssembliesList()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var engine = Directory.CreateDirectory(Path.Combine(root, "src", "Reclave.Engine")).FullName;
            Directory.CreateDirectory(Path.Combine(root, "src", "Reclave.Engine.Client"));
            File.WriteAllText(Path.Combine(engine, "Bad.cs"), "namespace Reclave.Engine.Client;" + "\n");
            var tool = Directory.CreateDirectory(Path.Combine(root, "tools", "Reclave.Bad")).FullName;
            File.WriteAllText(Path.Combine(tool, "Bad.cs"), "namespace Reclave.Engine;" + "\n");
            Directory.CreateDirectory(Path.Combine(root, "tests", "Reclave.Tests"));
            Assert.Equal(2, ProductNamespaceOffenders(root).Count);
            File.WriteAllText(Path.Combine(tool, "None.cs"), "using System;\ninternal static class None;\n");
            File.WriteAllText(Path.Combine(tool, "Program.cs"), "return 0;\n");
            Assert.Contains("None.cs: no namespace", ProductNamespaceOffenders(root));
            Assert.Equal(3, ProductNamespaceOffenders(root).Count);
        }
        finally { Directory.Delete(root, true); }
    }

    // ReviewV6 #289 (#250 rest): the scan core takes the root so a fixture tree can
    // prove the tops and the assemblies list are really used.
    internal static List<string> NamespaceOffenders(string root, string[] tops)
    {
        var offenders = new List<string>();
        var assemblies = tops.SelectMany(top => Directory.GetDirectories(Path.Combine(root, top)))
            .Select(directory => Path.GetFileName(directory)!).ToList();
        foreach (var project in tops.SelectMany(top => Directory.GetDirectories(Path.Combine(root, top))))
        {
            var name = Path.GetFileName(project);
            foreach (var file in Directory.GetFiles(project, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) { continue; }
                // ReviewV12 T12-9: a type without a namespace belongs to no assembly's. Only the file of
                // top-level statements has none.
                var text = File.ReadLines(file).ToList();
                if (!text.Any(line => line.StartsWith("namespace ", StringComparison.Ordinal)) && text.Any(line => TopLevelType().IsMatch(line)))
                {
                    offenders.Add($"{Path.GetFileName(file)}: no namespace");
                }

                foreach (var line in text)
                {
                    if (DeclaredNamespace(line) is { } ns && !AssemblyOwnsNamespace(name, ns, assemblies))
                    {
                        offenders.Add($"{Path.GetFileName(file)}: {ns}");
                    }
                }
            }
        }

        return offenders;
    }

    // The product rule itself: every product top counts (ReviewV6 #290, #250 rest).
    internal static List<string> ProductNamespaceOffenders(string root) => NamespaceOffenders(root, ProductTops);

    [GeneratedRegex(@"^(?:(?:public|internal|file|static|sealed|abstract|partial|readonly|ref|unsafe) )*(?:class|struct|interface|enum|record|delegate) ")]
    private static partial Regex TopLevelType();

    // File-scoped declaration only; the codebase has no block-scoped namespaces.
    internal static string? DeclaredNamespace(string line) =>
        line.StartsWith("namespace ", StringComparison.Ordinal)
            ? line["namespace ".Length..].Trim().TrimEnd(';')
            : null;

    // The IsExternalInit polyfill ships the framework's namespace on purpose, but only the Generators
    // project that ships it may declare it (ReviewV4 I4-5). The shared test builders serve the
    // Formats.Tests suite from the TestKit project.
    // ReviewV4 I4-5: ownership goes to the longest product assembly name that prefixes the
    // namespace - Engine may not declare Reclave.Engine.Client while that assembly exists.
    internal static bool AssemblyOwnsNamespace(string assembly, string ns, IReadOnlyCollection<string>? assemblies = null) =>
        (ns == assembly || ns.StartsWith(assembly + ".", StringComparison.Ordinal))
        && !(assemblies?.Any(other => other.Length > assembly.Length
            && (ns == other || ns.StartsWith(other + ".", StringComparison.Ordinal))) ?? false)
        || (assembly == "Reclave.Generators" && ns == "System.Runtime.CompilerServices")
        || (assembly == "Reclave.TestKit" && ns == "Reclave.Formats.Tests");
    private static readonly string[] ProductTops = ["src", "tools", "tests"];

    /// <summary>ReviewV3 I-6: every relative link in the live docs and sources names a file that exists, and every anchor names a heading.</summary>
    [Fact]
    public void RelativeLinksNameExistingFilesAndAnchors()
    {
        // Frozen evidence stays untouched: analysis/work snapshots keep the links of their moment.
        // Live files may name a file of that untracked scratch (dumps, censuses), but not link to it:
        // in the public repository the link is dead (ReviewV11 I11-2). CheckTarget exempts the bare
        // names and verifies everything else against git ls-files (ReviewV4 #226), so the result
        // never depends on local ignored files.
        var root = RepositoryRoot();
        var tracked = TrackedFiles(root);
        var offenders = new HashSet<string>(StringComparer.Ordinal);
        var scanned = 0;
        var verifiedFile = 0;
        var verifiedRoot = 0;
        foreach (var file in LiveTextFiles(root).Where(file => LinkedExtensions.Contains(Path.GetExtension(file))))
        {
            var directory = Path.GetDirectoryName(file)!;
            // ReviewV6 I6-7: the owner is the repo-relative path - README.md files differ.
            var owner = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            var text = File.ReadAllText(file);
            var fileTargets = FileRelativeTargets(text);
            var rootTargets = RootRelativeTargets(text);
            scanned += fileTargets.Count + rootTargets.Count;
            foreach (var target in fileTargets)
            {
                if (CheckTarget(root, directory, owner, target, offenders, tracked, link: true)) { verifiedFile++; }
            }

            foreach (var target in rootTargets)
            {
                if (CheckTarget(root, root, owner, target, offenders, tracked)) { verifiedRoot++; }
            }
        }

        Assert.Empty(offenders);
        // ReviewV4 I4-1b: the scan must actually see targets - an empty scan would pass
        // vacuously, and README plus tools scripts are in scope.
        Assert.True(scanned >= 3000, $"Only {scanned} link targets scanned.");
        // ReviewV5 I5-2 (filed under ReviewV4 #244): the floor counts targets actually
        // verified against the tracked set, not merely found - a broken matcher that
        // exempts everything must turn this red.
        // ReviewV6 I6-6: floors per link kind, near the measured counts - a matcher that
        // goes empty for one kind (BarePath) or a scan that skips a tree (analysis/)
        // falls under its floor instead of passing on the other kind's count. Measured
        // 2026-12-12, after the links into analysis/work became plain names: 3252 scanned; the
        // verified counts, 2710 file-relative and 343 root-relative of 2026-12-09, never held them.
        Assert.True(verifiedFile >= 2400, $"Only {verifiedFile} file-relative link targets verified.");
        Assert.True(verifiedRoot >= 300, $"Only {verifiedRoot} root-relative link targets verified.");
        // ReviewV5 I5-3 (filed under ReviewV4 #244): the root README itself is scanned,
        // not just any README under analysis/.
        Assert.Contains(Path.Combine(root, "README.md"), LiveTextFiles(root));
        Assert.True(LiveTextFiles(root).Any(file => file.EndsWith(".ps1")), "No tools scripts scanned.");
    }

    private static readonly HashSet<string> LinkedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".md", ".cs", ".ps1", ".yml", ".sh", ".py" };

    /// <summary>Self-check: the link matchers see markdown, reference and bare targets, split anchors and line suffixes.</summary>
    [Fact]
    public void LinkMatchersSeeTheirPatterns()
    {
        Assert.Equal(["RuleTests.cs"], FileRelativeTargets("[x](RuleTests.cs)"));
        Assert.Equal(["RuleTests.cs#12"], FileRelativeTargets("[x](RuleTests.cs#12)"));
        Assert.Equal(["tests/Reclave.Engine.Tests/RuleTests.cs"], FileRelativeTargets("[x]: tests/Reclave.Engine.Tests/RuleTests.cs"));
        Assert.Equal(["tests/Reclave.Engine.Tests/RuleTests.cs"], RootRelativeTargets("see tests/Reclave.Engine.Tests/RuleTests.cs, next"));
        Assert.Equal(["tools/stage59-play.ps1"], RootRelativeTargets("run tools/stage59-play.ps1."));
        // ReviewV12 T12-8: a title after the target, a path under .github, a folder merely called bin or
        // obj, and a comment in a block of code that looked like a heading.
        Assert.Equal(["a.md"], FileRelativeTargets("[x](a.md \"The title\")"));
        Assert.Equal([".github/" + "workflows/none.yml"], RootRelativeTargets("see .github/" + "workflows/none.yml."));
        Assert.True(IsIgnoredScratch("src/Reclave.Engine/bin/Release"));
        Assert.False(IsIgnoredScratch("docs/" + "obj/missing.md"));
        var fenced = Path.GetTempFileName();
        try
        {
            File.WriteAllText(fenced, "# Real\n```sh\n# not-one\n```\n## Last\n");
            Assert.Equal(["last", "real"], ExpandedAnchors(fenced).Order(StringComparer.Ordinal));
        }
        finally { File.Delete(fenced); }

        Assert.Empty(RootRelativeTargets("see a...b and x-"));
        Assert.Empty(FileRelativeTargets("[IO.Directory]::CreateDirectory($x)"));
        Assert.Equal(("a.md", "frag"), SplitAnchor("a.md#frag"));
        Assert.Equal(("a.md:12", ""), SplitAnchor("a.md:12"));
        var lines = LineSuffix().Match("other.md:33-34,76");
        Assert.True(lines.Success);
        Assert.Equal(":33-34,76", lines.Value);
        // A :line suffix past the end of the file is an offender, like a dangling #line fragment.
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var file = Path.Combine(directory, "doc.md");
            File.WriteAllLines(file, ["# H", "a", "b"]);
            var offenders = new HashSet<string>(StringComparer.Ordinal);
            var tracked = new HashSet<string>(StringComparer.Ordinal) { "doc.md" };
            Assert.True(CheckTarget(directory, directory, "owner.md", "doc.md:2", offenders, tracked));
            Assert.Empty(offenders);
            CheckTarget(directory, directory, "owner.md", "doc.md:4", offenders, tracked);
            Assert.Single(offenders);
            // ReviewV5 I5-1 (filed under ReviewV4 #226): a file that exists on disk but is
            // not tracked does not mask a dead link.
            // ReviewV6 I6-7: a link to the root directory itself is not an offender.
            var sub = Directory.CreateDirectory(Path.Combine(directory, "sub")).FullName;
            Assert.True(CheckTarget(directory, sub, "sub/owner.md", "..", offenders, tracked));
            Assert.Single(offenders);
            // ReviewV9 I9-7: a link from the root of the repository, as GitHub reads it.
            Assert.True(CheckTarget(directory, sub, "sub/owner.md", "/doc.md", offenders, tracked));
            Assert.Single(offenders);
            Assert.True(CheckTarget(directory, sub, "sub/owner.md", "/missing.md", offenders, tracked));
            Assert.Equal(2, offenders.Count);
            offenders.Remove("sub/owner.md: missing.md");
            // ReviewV6 I6-7 + ReviewV7 I7-7: the ignored dump extensions are scratch wherever they sit.
            Assert.True(IsIgnoredScratch("analysis/names/Enclave.exe.asm"));
            Assert.False(IsIgnoredScratch("analysis/" + "names/v6-missing" + ".idc"));
            Assert.True(IsIgnoredScratch("analysis/ida/enclave_exe_names.idc"));
            Assert.False(CheckTarget(directory, directory, "owner.md", "analysis/" + "work/census.json", offenders, tracked));
            Assert.Single(offenders);
            Assert.True(CheckTarget(directory, directory, "owner.md", "analysis/" + "work/census.json", [], tracked, link: true));
            Assert.False(IsIgnoredScratch("docs/" + "plans/stage-4-network" + ".md"));
            File.WriteAllText(Path.Combine(directory, "untracked.md"), "x");
            Assert.True(CheckTarget(directory, directory, "owner.md", "untracked.md", offenders, tracked));
            Assert.Equal(2, offenders.Count);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>Self-check (ReviewV5 #266, I5-8): a #L fragment on a non-markdown target names a real line, like the :line suffix.</summary>
    [Fact]
    public void LineFragmentOnNonMarkdownNamesARealLine()
    {
        // Program.cs#L9999 fails like doc.md:9999 does; ranges
        // take their last line. The docs' own #L<n> links stay green through the repo scan.
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var file = Path.Combine(directory, "prog.cs");
            File.WriteAllLines(file, ["# H", "a", "b"]);
            var offenders = new HashSet<string>(StringComparer.Ordinal);
            var tracked = new HashSet<string>(StringComparer.Ordinal) { "prog.cs" };
            Assert.True(CheckTarget(directory, directory, "owner.md", "prog.cs#L2", offenders, tracked));
            Assert.Empty(offenders);
            CheckTarget(directory, directory, "owner.md", "prog.cs#L4", offenders, tracked);
            Assert.Single(offenders);
            CheckTarget(directory, directory, "owner.md", "prog.cs#L2-L99", offenders, tracked);
            Assert.Equal(2, offenders.Count);
        }
        finally { Directory.Delete(directory, true); }
    }

    // Folders the repository never tracks (.gitignore): frozen work snapshots and the IDA dump folder.
    // The local plans and reviews are ignored too, but live files may not point into them.
    private static readonly string[] ScratchFolders = ["analysis/work", "analysis/ida"];

    private static bool InScratchFolder(string path) =>
        ScratchFolders.Any(folder => path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal));

    // Scratch the repository never tracks: the folders above, IDA dumps and local build output,
    // in repository-relative form with forward slashes.
    internal static bool IsIgnoredScratch(string relative)
    {
        var path = relative.Replace(Path.DirectorySeparatorChar, '/');
        if (InScratchFolder(path)) { return true; }
        // Build output lies in bin and obj of a project's folder; elsewhere the name is an ordinary one.
        if (path.Split('/') is [("src" or "tools" or "tests"), _, ("bin" or "obj"), ..]) { return true; }
        // ReviewV6 I6-7 + ReviewV7 I7-7: the dump extensions .gitignore names are
        // scratch wherever they sit; a tracked .idc or .md is a real target.
        return path.EndsWith(".asm", StringComparison.Ordinal) || path.EndsWith(".dll.c", StringComparison.Ordinal)
            || path.EndsWith(".exe.c", StringComparison.Ordinal) || path.EndsWith(".id0", StringComparison.Ordinal)
            || path.EndsWith(".id1", StringComparison.Ordinal) || path.EndsWith(".id2", StringComparison.Ordinal)
            || path.EndsWith(".nam", StringComparison.Ordinal) || path.EndsWith(".til", StringComparison.Ordinal)
            || path.EndsWith(".i64", StringComparison.Ordinal) || path.EndsWith(".idb", StringComparison.Ordinal);
    }

    // ReviewV12 T12-2: the game's own files and IDA's exports of it never enter the public tree, in
    // whatever case they are named; .gitignore is the first guard, this is the second.
    private static readonly string[] OriginalExtensions =
    [
        ".xrg", ".xtc", ".xtx", ".xwc", ".xw", ".xmd", ".xsa", ".xsu", ".xfc", ".xdf", ".bik", ".mosimage",
        ".asm", ".dll.c", ".exe.c", ".i64", ".idb", ".id0", ".id1", ".id2", ".nam", ".til",
    ];

    internal static bool IsOriginalFile(string path) => OriginalExtensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void NoFileOfTheOriginalIsTracked()
    {
        Assert.Equal([], TrackedFiles(RepositoryRoot()).Where(IsOriginalFile).Order(StringComparer.Ordinal));
        Assert.True(IsOriginalFile("Worlds/Vatar.XW") && IsOriginalFile("a/b.MosImage") && IsOriginalFile("GameClasses.dll.c"));
        Assert.False(IsOriginalFile("src/Reclave.Formats/Worlds/World.cs"));
    }

    // Each of the game's extensions is ignored in any case (git matches .gitignore by case on Linux).
    [Fact]
    public void GitIgnoresTheOriginalsFilesInAnyCase()
    {
        var patterns = File.ReadAllLines(Path.Combine(RepositoryRoot(), ".gitignore"));
        foreach (var extension in OriginalExtensions.TakeWhile(extension => extension != ".asm"))
        {
            var pattern = "*." + string.Concat(extension[1..].Select(letter => $"[{letter}{char.ToUpperInvariant(letter)}]"));
            Assert.Contains(pattern, patterns);
        }
    }

    // The tracked set the link check stands on: names as git reports them (forward slashes).
    private static readonly Dictionary<string, HashSet<string>> TrackedCache = new(StringComparer.Ordinal);

    internal static HashSet<string> TrackedFiles(string root) => TrackedFiles(root, "git");

    // The git executable is a parameter so a test can name one that does not exist.
    internal static HashSet<string> TrackedFiles(string root, string git)
    {
        lock (TrackedCache) { if (TrackedCache.TryGetValue(root, out var cached)) { return cached; } }
        // ReviewV7 I7-6: a tree git cannot list (no git in PATH, or no .git in a
        // ZIP export) still scans - the files on disk stand in for the tracked set
        // instead of every scan going red. The old count floor (> 1050) broke the same way.
        HashSet<string> tracked;
        if (GitListing(root, git, "ls-files -z") is { } names)
        {
            tracked = new HashSet<string>(names, StringComparer.Ordinal);
            Assert.True(tracked.Count > 0, "git ls-files saw no files.");
            Assert.Contains("README.md", tracked);
            Assert.Contains("Reclave.slnx", tracked);
            Assert.Contains("src/Reclave.Desktop/Reclave.Desktop.csproj", tracked);
        }
        else
        {
            tracked = FilesystemTrackedFiles(root);
        }

        lock (TrackedCache) { TrackedCache[root] = tracked; }
        return tracked;
    }

    // git <arguments> in root as NUL-separated entries, or null when git cannot
    // answer: no such executable (Win32Exception) or a failed run (no .git). Both
    // mean one thing to the scans - the caller's filesystem stand-in applies
    // (ReviewV7 I7-6 + #290: the two branches no longer repeat that fallback).
    private static string[]? GitListing(string root, string git, string arguments)
    {
        var start = new ProcessStartInfo(git, arguments)
        {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        Process process;
        try { process = Process.Start(start)!; }
        catch (System.ComponentModel.Win32Exception) { return null; }

        using var running = process;
        var output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? output.Split('\0', StringSplitOptions.RemoveEmptyEntries) : null;
    }

    // The filesystem stand-in for the tracked set (ReviewV7 I7-6): every file on
    // disk outside .git and build output.
    internal static HashSet<string> FilesystemTrackedFiles(string root) =>
        new(Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(name => !name.Split('/').Any(part => part is ".git" or "bin" or "obj")), StringComparer.Ordinal);

    // True when the target was actually verified (not skipped or exempt).
    internal static bool CheckTarget(string root, string baseDirectory, string owner, string target, HashSet<string> offenders, IReadOnlySet<string> tracked, bool link = false)
    {
        // ReviewV9 I9-7: GitHub reads a target with one leading slash from the root of the
        // repository; it was taken for a path of the disk and never checked.
        if (target.Length > 1 && target[0] == '/' && target[1] != '/')
        {
            baseDirectory = root;
            target = target[1..];
        }

        if (target.Length == 0 || target.StartsWith('<') || Path.IsPathRooted(target)
            || target.StartsWith("http://", StringComparison.Ordinal) || target.StartsWith("https://", StringComparison.Ordinal)
            || target.StartsWith("mailto:", StringComparison.Ordinal)
            || target.IndexOfAny(['*', '?', '{', '}', '<', '>', '|']) >= 0)
        {
            return false;
        }

        var (rawPath, fragment) = SplitAnchor(target);
        var lines = LineSuffix().Match(rawPath);
        var path = lines.Success ? rawPath[..lines.Index] : rawPath;
        var absolute = path.Length == 0
            ? Path.Combine(baseDirectory, Path.GetFileName(owner))
            : Path.GetFullPath(Path.Combine(baseDirectory, path.Replace('/', Path.DirectorySeparatorChar)));
        // ReviewV5 I5-9 (filed under ReviewV4 #226): a sibling directory sharing the
        // root's name prefix is outside, not inside.
        if (absolute != root && !absolute.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) { return false; }
        // Frozen evidence and local build output are untracked by design (.gitignore: analysis/work/,
        // bin/, obj/; IDA dumps: never publish): live docs name files of that scratch, so the check
        // exempts them instead of depending on local ignored files - all but a link into its folders.
        var relative = Path.GetRelativePath(root, absolute).Replace(Path.DirectorySeparatorChar, '/').TrimEnd('/');
        // ReviewV5 I5-1 (filed under ReviewV4 #226): existence means tracked by git -
        // an untracked local file (ignored scratch aside) never masks a dead link.
        // A directory exists when a tracked file lives under it.
        // ReviewV6 I6-7: a link to the root itself ([x](..)) names the root directory.
        var exists = relative is "" or "."
            || tracked.Contains(relative)
            || tracked.Any(name => name.StartsWith(relative + "/", StringComparison.Ordinal));
        if (!exists && IsIgnoredScratch(relative) && !(link && InScratchFolder(relative)))
        {
            return false;
        }

        if (!exists)
        {
            offenders.Add($"{owner}: {target}");
            return true;
        }

        // ReviewV4 I4-1b: a :line suffix names a real line, like #line fragments do.
        if (lines.Success && File.Exists(absolute))
        {
            var last = Regex.Split(lines.Value, @"[^\d]+").Where(part => part.Length > 0).Select(int.Parse).Max();
            if (last > File.ReadAllLines(absolute).Length) { offenders.Add($"{owner}: {target}"); return true; }
        }

        // ReviewV5 #266 (I5-8): a #L<n> fragment on a non-md target names a line like
        // the :line suffix does - a dangling one (Program.cs#L9999) is an offender too.
        if (fragment.Length > 0 && !absolute.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            && File.Exists(absolute) && TryLineFragment(fragment, out var lastLine)
            && lastLine > File.ReadAllLines(absolute).Length)
        {
            offenders.Add($"{owner}: {target}");
        }

        if (fragment.Length > 0 && absolute.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            && File.Exists(absolute) && !AnchorExists(absolute, fragment))
        {
            offenders.Add($"{owner}: {target}");
        }

        return true;
    }

    // ReviewV7 I7-4/I7-5 + ReviewV6 #282: the live set is every tracked text file as git reports
    // it (ls-files --eol: i/lf, i/crlf, i/mixed, plus i/-text that is not binary
    // by extension or NUL byte - a lone-CR file reports as i/-text) - the
    // old extension tops (md/cs/ps1) left project, data and script files (csproj,
    // json, py, props, slnx...) outside the CR and mojibake scans, and the md tops
    // missed the tracked Markdown under src/. Without git the tracked set stands
    // in, minus known binary extensions.
    internal static List<string> LiveTextFiles(string root) =>
        [.. TrackedTextFiles(root).Select(name => Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar))).Order(StringComparer.Ordinal)];

    private static readonly string[] BinaryExtensions = [".xrg", ".jpg", ".jpeg", ".png", ".gif", ".ico", ".dll", ".exe", ".zip", ".7z", ".pdf", ".wav", ".ogg", ".mp4", ".bik", ".dds", ".bin"];

    internal static HashSet<string> TrackedTextFiles(string root) => TrackedTextFiles(root, "git");

    internal static HashSet<string> TrackedTextFiles(string root, string git)
    {
        if (GitListing(root, git, "ls-files --eol -z") is not { } entries)
        {
            return new HashSet<string>(TrackedFiles(root, git).Where(name => !BinaryExtensions.Any(name.EndsWith)), StringComparer.Ordinal);
        }

        var text = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var tab = entry.IndexOf('\t');
            if (tab < 0) { continue; }
            var eol = entry[..tab];
            var name = entry[(tab + 1)..];
            if (eol.StartsWith("i/lf", StringComparison.Ordinal) || eol.StartsWith("i/crlf", StringComparison.Ordinal) || eol.StartsWith("i/mixed", StringComparison.Ordinal))
            { text.Add(name); }
            // ReviewV6 #282: git marks a file holding a lone CR as binary
            // (i/-text) - exactly the file the CR scan exists to catch. It joins
            // the set unless it is binary by extension or by a NUL byte.
            else if (eol.StartsWith("i/-text", StringComparison.Ordinal)
                && !BinaryExtensions.Any(name.EndsWith)
                && Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)) is { } full
                && File.Exists(full) && !File.ReadAllBytes(full).Contains((byte)0))
            { text.Add(name); }
        }

        return text;
    }

    // Markdown link targets resolve against the linking file.
    internal static List<string> FileRelativeTargets(string text)
    {
        var targets = LinkTarget().Matches(text).Select(match => match.Groups[1].Value)
            .Concat(ReferenceTarget().Matches(text).Select(match => match.Groups[1].Value));
        return targets.ToList();
    }

    // Bare docs-like path tokens in text and code comments are repo-root-relative by convention.
    internal static List<string> RootRelativeTargets(string text) =>
        BarePath().Matches(text)
            .Select(match => match.Groups[0].Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '\\', '"'))
            .Where(target => target.Length > 0 && !target.Contains("...", StringComparison.Ordinal) && !target.EndsWith('-')).ToList();

    // A GitHub #L10 (or #L10-L20) line fragment, like the :line suffix.
    internal static bool TryLineFragment(string fragment, out int last)
    {
        last = 0;
        if (!fragment.StartsWith('L')) { return false; }
        var parts = fragment[1..].Split("-L", StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Length > 2) { return false; }
        var numbers = new List<int>();
        foreach (var part in parts)
        {
            if (!int.TryParse(part, out var number) || number <= 0) { return false; }
            numbers.Add(number);
        }

        last = numbers.Max();
        return true;
    }

    internal static (string Path, string Fragment) SplitAnchor(string target)
    {
        var hash = target.IndexOf('#');
        return hash < 0 ? (target, "") : (target[..hash], target[(hash + 1)..]);
    }

    // A GitHub-style heading slug, or a line reference of the docs' own convention (stage-5-5-ai-combat-script.md#33-34,76).
    internal static bool AnchorExists(string file, string fragment)
    {
        if (LineReference().IsMatch(fragment))
        {
            var last = fragment.Split([',', '-'], StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Max();
            return last <= File.ReadAllLines(file).Length;
        }

        return ExpandedAnchors(file).Contains(fragment);
    }

    // GitHub deduplicates repeated slugs with -1, -2, ...; explicit <a id> anchors count as well.
    internal static HashSet<string> ExpandedAnchors(string file)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var fenced = false;
        var slugs = File.ReadLines(file)
            .Where(line =>
            {
                // A '#' inside a fenced block of code is a comment, not a heading.
                if (line.TrimStart() is var trimmed && (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))) { fenced = !fenced; }
                return !fenced && line.StartsWith('#');
            })
            .Select(line => Slug(line.TrimStart('#').Trim()))
            .Concat(IdAnchor().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value));
        foreach (var slug in slugs)
        {
            counts.TryGetValue(slug, out var seen);
            set.Add(seen == 0 ? slug : slug + "-" + seen);
            counts[slug] = seen + 1;
        }

        return set;
    }

    internal static string Slug(string heading)
    {
        var dashed = Regex.Replace(heading.ToLowerInvariant(), @"\s+", "-");
        return string.Concat(dashed.Where(character => char.IsLetterOrDigit(character) || character is '-' or '_'));
    }

    // ReviewV4 G4-4: a run of cp1251 pairs — every Cyrillic letter of UTF-8 decoded as
    // cp1251 starts with Er/Es (0xD0/0xD1) followed by a 0x80-0xBF second byte. The class
    // spells those 64 second bytes; legit text never holds two such pairs in a row.
    [GeneratedRegex(@"(?:[\u0420\u0421][\u0402\u0403\u201A\u0453\u201E\u2026\u2020\u2021\u20AC\u2030\u0409\u2039\u040A\u040C\u040B\u040F\u0452\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u0098\u2122\u0459\u203A\u045A\u045C\u045B\u045F\u00A0\u040E\u045E\u0408\u00A4\u0490\u00A6\u00A7\u0401\u00A9\u0404\u00AB\u00AC\u00AD\u00AE\u0407\u00B0\u00B1\u0406\u0456\u0491\u00B5\u00B6\u00B7\u0451\u2116\u0454\u00BB\u0458\u0405\u0455\u0457]){2,}")]
    private static partial Regex MojibakeRun();

    // A link in Markdown, with or without a title after its target.
    [GeneratedRegex(@"\]\(([^)\s]+)(?:\s+(?:""[^""]*""|'[^']*'))?\s*\)")]
    private static partial Regex LinkTarget();

    [GeneratedRegex(@"(?m)^\s{0,3}\[[^\]]+\]:(?!:)\s*(\S+)")]
    private static partial Regex ReferenceTarget();

    [GeneratedRegex(@"(?<![\w/.-])(?:docs|analysis|tools|src|tests|\.github)/[^\s""'`<>()\[\]]+")]
    private static partial Regex BarePath();

    [GeneratedRegex(@"^\d+(-\d+)?(,\d+)*$")]
    private static partial Regex LineReference();

    [GeneratedRegex(@":\d+([–—-]\d+)?(,\d+([–—-]\d+)?)*$")]
    private static partial Regex LineSuffix();

    [GeneratedRegex(@"<[^>]*?\s(?:id|name)=""([^""]+)""")]
    private static partial Regex IdAnchor();

    /// <summary>ReviewV2 I7: no shared sources through relative Compile Include — shared code lives in libraries behind ProjectReference.</summary>
    [Fact]
    public void NoRelativeCompileIncludes()
    {
        var root = RepositoryRoot();
        var offenders = new List<string>();
        // Only the product graph: sibling checkouts and analysis probes are not part of it.
        var projects = ProductTops
            .SelectMany(top => Directory.GetFiles(Path.Combine(root, top), "*.csproj", SearchOption.AllDirectories));
        foreach (var project in projects.Order(StringComparer.Ordinal))
        {
            foreach (var include in RelativeCompileIncludes(LoadProject(project)))
            {
                offenders.Add($"{Path.GetFileName(project)}: {include}");
            }
        }

        Assert.Empty(offenders);
    }

    /// <summary>ReviewV2 I15: the publish-property strip on Generators references lives in exactly one place — Directory.Build.targets — and covers every Generators reference.</summary>
    [Fact]
    public void GeneratorReferenceMetadataIsCentralized()
    {
        var root = RepositoryRoot();
        var document = LoadProject(Path.Combine(root, "Directory.Build.targets"));
        var update = Assert.Single(document.Root!.Elements("ItemGroup").Elements("ProjectReference"),
            element => element.Attribute("Update")?.Value.Contains("Generators.csproj", StringComparison.Ordinal) == true);
        Assert.NotNull(update.Attribute("GlobalPropertiesToRemove"));
        var projects = ProductTops
            .SelectMany(top => Directory.GetFiles(Path.Combine(root, top), "*.csproj", SearchOption.AllDirectories))
            .Order(StringComparer.Ordinal)
            .Select(path => (File: Path.GetFileName(path)!, Project: LoadProject(path)));
        Assert.Empty(GeneratorCoverageOffenders(document, projects));
    }

    // The centralization I15 stands on: every Generators reference of every product project is covered by the targets Update, and no csproj repeats the strip.
    internal static string[] GeneratorCoverageOffenders(XDocument targets, IEnumerable<(string File, XDocument Project)> projects)
    {
        var covered = targets.Root!.Elements("ItemGroup").Elements("ProjectReference")
            .Where(element => element.Attribute("Update")?.Value.Contains("Generators.csproj", StringComparison.Ordinal) == true)
            .SelectMany(element => element.Attribute("Update")!.Value.Split(';'))
            .Select(spec => spec.Replace('/', '\\')).ToHashSet(StringComparer.Ordinal);
        var offenders = new List<string>();
        foreach (var (file, project) in projects)
        {
            foreach (var element in project.Root!.Elements("ItemGroup").Elements("ProjectReference"))
            {
                if (element.Attribute("GlobalPropertiesToRemove") is not null) { offenders.Add($"{file} repeats the strip"); }
                var include = element.Attribute("Include")?.Value.Replace('/', '\\');
                if (include is not null && include.Contains("Generators.csproj", StringComparison.Ordinal) && !covered.Contains(include))
                {
                    offenders.Add($"{file}: {include} not covered");
                }
            }
        }

        return [.. offenders];
    }

    /// <summary>Self-check: the centralization logic catches an inline strip and an uncovered reference.</summary>
    [Fact]
    public void GeneratorCoverageCatchesInlineStripAndGaps()
    {
        var targets = XDocument.Parse("<Project><ItemGroup><ProjectReference Update=\"..\\Reclave.Generators\\Reclave.Generators.csproj\" GlobalPropertiesToRemove=\"x\" /></ItemGroup></Project>");
        var inline = XDocument.Parse("<Project><ItemGroup><ProjectReference Include=\"..\\Reclave.Game\\Reclave.Game.csproj\" GlobalPropertiesToRemove=\"x\" /></ItemGroup></Project>");
        Assert.Contains(GeneratorCoverageOffenders(targets, [("Inline.csproj", inline)]), offender => offender.Contains("repeats the strip"));
        var gap = XDocument.Parse("<Project><ItemGroup><ProjectReference Include=\"..\\..\\src\\Reclave.Generators\\Reclave.Generators.csproj\" /></ItemGroup></Project>");
        Assert.Contains(GeneratorCoverageOffenders(targets, [("Gap.csproj", gap)]), offender => offender.Contains("not covered"));
        var clean = XDocument.Parse("<Project><ItemGroup><ProjectReference Include=\"..\\Reclave.Generators\\Reclave.Generators.csproj\" /></ItemGroup></Project>");
        Assert.Empty(GeneratorCoverageOffenders(targets, [("Clean.csproj", clean)]));
    }

    /// <summary>ReviewV2 I12: only supported launchers live at tools/ top level; one-shot verifications stay in history.</summary>
    [Fact]
    public void ToolsTopLevelHasNoOneShotScripts()
    {
        var root = RepositoryRoot();
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "stage59-play.ps1", "stage59-udp.ps1", "network-matrix.ps1", "server-repeat.ps1" };
        var offenders = Directory.GetFiles(Path.Combine(root, "tools"), "*.*", SearchOption.TopDirectoryOnly)
            .Select(file => Path.GetFileName(file)!)
            .Where(name => IsUnlistedTopLevelScript(name, allowed)).Order(StringComparer.Ordinal).ToList();
        Assert.Empty(offenders);
    }

    /// <summary>Self-check: the text matchers see parent-relative includes and unlisted one-shot scripts.</summary>
    [Fact]
    public void ProjectTextMatchersSeeTheirPatterns()
    {
        Assert.Equal(["..\\Shared\\Thing.cs"], RelativeCompileIncludes(XDocument.Parse("<Project><ItemGroup><Compile Include=\"..\\Shared\\Thing.cs\" /></ItemGroup></Project>")));
        Assert.Equal(["../Shared/Thing.cs"], RelativeCompileIncludes(XDocument.Parse("<Project><ItemGroup><Compile Include='../Shared/Thing.cs' /></ItemGroup></Project>")));
        Assert.Equal(["..\\Thing.cs"], RelativeCompileIncludes(XDocument.Parse("<Project><ItemGroup><Compile Link=\"Thing.cs\" Include=\"..\\Thing.cs\" /></ItemGroup></Project>")));
        Assert.Empty(RelativeCompileIncludes(XDocument.Parse("<Project><ItemGroup><Compile Include=\"Thing.cs\" /></ItemGroup></Project>")));
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "server-repeat.ps1" };
        Assert.True(IsUnlistedTopLevelScript("scratch-check.py", allowed));
        Assert.False(IsUnlistedTopLevelScript("server-repeat.ps1", allowed));
        Assert.False(IsUnlistedTopLevelScript("README.md", allowed));
        Assert.Equal("Reclave.Foo", DeclaredNamespace("namespace Reclave.Foo;"));
        Assert.Null(DeclaredNamespace("using Reclave.Foo;"));
        Assert.True(AssemblyOwnsNamespace("Reclave.Foo", "Reclave.Foo.Bar"));
        Assert.True(AssemblyOwnsNamespace("Reclave.Generators", "System.Runtime.CompilerServices"));
        Assert.False(AssemblyOwnsNamespace("Reclave.Diagnostics", "Reclave.Desktop"));
        // ReviewV4 I4-5: the polyfill exception is the Generators project alone; the shared
        // test builders stay in the suite namespace they serve.
        Assert.False(AssemblyOwnsNamespace("Reclave.Diagnostics", "System.Runtime.CompilerServices"));
        Assert.False(AssemblyOwnsNamespace("Reclave.Engine.Tests", "Reclave.Formats.Tests"));
        Assert.True(AssemblyOwnsNamespace("Reclave.TestKit", "Reclave.Formats.Tests"));
        // ReviewV4 I4-5: a longer product assembly name owns its namespace, not the prefix.
        Assert.False(AssemblyOwnsNamespace("Reclave.Engine", "Reclave.Engine.Client", ["Reclave.Engine", "Reclave.Engine.Client"]));
        Assert.True(AssemblyOwnsNamespace("Reclave.Engine.Client", "Reclave.Engine.Client", ["Reclave.Engine", "Reclave.Engine.Client"]));
        Assert.True(AssemblyOwnsNamespace("Reclave.Engine", "Reclave.Engine.Physics", ["Reclave.Engine", "Reclave.Engine.Client"]));
    }

    /// <summary>Self-check (ReviewV6 #281): every construct here went past the old reader of
    /// project text while MSBuild applied it, so the rules must see them through Evaluate.</summary>
    [Fact]
    public void EvaluationSeesWhatProjectTextHides()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            // An import through a property, a NoWarn with commas and one only under Release.
            File.WriteAllText(Path.Combine(root, "hidden.props"), """
                <Project>
                  <PropertyGroup><NoWarn>$(NoWarn),IL2104</NoWarn></PropertyGroup>
                  <PropertyGroup Condition="'$(Configuration)' == 'Release'"><NoWarn>$(NoWarn);IL3053</NoWarn></PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(root, "Directory.Build.props"),
                "<Project><PropertyGroup><Hidden>$(MSBuildThisFileDirectory)hidden.props</Hidden></PropertyGroup></Project>");
            // Directory.Build.rsp: the command line gets a say no project file shows.
            File.WriteAllText(Path.Combine(root, "Directory.Build.rsp"), "-p:EnableTrimAnalyzer=false");
            // A value from another property, picked by Choose, after an explicit true.
            var project = Path.Combine(root, "Fixture.csproj");
            File.WriteAllText(project, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <IsAotCompatible>true</IsAotCompatible>
                    <EnableAotAnalyzer>true</EnableAotAnalyzer>
                    <Off>false</Off>
                  </PropertyGroup>
                  <Import Project="$(Hidden)" />
                  <Choose>
                    <When Condition="'$(Off)' == 'false'"><PropertyGroup><EnableAotAnalyzer>$(Off)</EnableAotAnalyzer></PropertyGroup></When>
                    <Otherwise><PropertyGroup><EnableAotAnalyzer>true</EnableAotAnalyzer></PropertyGroup></Otherwise>
                  </Choose>
                  <Choose>
                    <When Condition="'$(Off)' == 'false'"><ItemGroup><ProjectReference Include="Ships.csproj" /></ItemGroup></When>
                  </Choose>
                  <ItemGroup><ProjectReference Include="Analyzer.csproj" OutputItemType="Analyzer" /></ItemGroup>
                </Project>
                """);
            var evaluated = Evaluate(project);
            Assert.False(IsTrue(evaluated, "EnableAotAnalyzer"));
            Assert.False(IsTrue(evaluated, "EnableTrimAnalyzer"));
            Assert.True(IsTrue(evaluated, "IsAotCompatible"));
            Assert.False(OptsIntoAotAnalysis(evaluated));
            Assert.Equal(["IL2104"], TrimSuppressions(evaluated));
            Assert.Equal(["IL2104", "IL3053"], TrimSuppressions(Evaluate(project, "Configuration=Release")));
            Assert.Equal([Path.Combine(root, "Ships.csproj")], evaluated.References);
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Self-check: the rule cores on plain values, each flag on its own.</summary>
    [Theory]
    [InlineData("true", "true", "true", true)]
    [InlineData("True", "TRUE", "true", true)]
    [InlineData("", "true", "true", false)]
    [InlineData("false", "true", "true", false)]
    [InlineData("true", "false", "true", false)]
    [InlineData("true", "true", "false", false)]
    [InlineData("true", "", "true", false)]
    [InlineData("true", "true", "", false)]
    public void TheAotRuleWantsEveryFlag(string compatible, string aot, string trim, bool opts)
    {
        var project = new EvaluatedProject("X.csproj", new Dictionary<string, string>
        {
            ["IsAotCompatible"] = compatible, ["EnableAotAnalyzer"] = aot, ["EnableTrimAnalyzer"] = trim,
        }, []);
        Assert.Equal(opts, OptsIntoAotAnalysis(project));
    }

    [Theory]
    [InlineData("CA1000;IL3053X;IL21040", new string[0])]
    [InlineData("$(NoWarn);IL2104", new[] { "IL2104" })]
    [InlineData("CA1000,IL3053", new[] { "IL3053" })]
    [InlineData(" il2104 ; IL3053 ", new[] { "il2104", "IL3053" })]
    [InlineData("CA1000;IL2026;IL3050;IL2075;IL1234", new[] { "IL2026", "IL3050", "IL2075" })]
    public void TheTrimRuleReadsNoWarnLikeTheCompiler(string noWarn, string[] codes)
    {
        var project = new EvaluatedProject("X.csproj", new Dictionary<string, string> { ["NoWarn"] = noWarn }, []);
        Assert.Equal(codes, TrimSuppressions(project));
    }

    /// <summary>ReviewV9 I9-4: only the exe keeps MonoGame's rollups as warnings, and nothing else.</summary>
    [Theory]
    [InlineData("$(WarningsNotAsErrors);IL2104;IL3053", true, new string[0])]
    [InlineData("IL2104;IL3053", false, new[] { "IL2104", "IL3053" })]
    [InlineData("IL2104;IL3050;IL2026", true, new[] { "IL3050", "IL2026" })]
    [InlineData("CS0618;NU1603", true, new string[0])]
    public void OnlyTheExeKeepsTheRollupsAsWarnings(string notAsErrors, bool exe, string[] codes)
    {
        var project = new EvaluatedProject("X.csproj", new Dictionary<string, string> { ["WarningsNotAsErrors"] = notAsErrors }, []);
        Assert.Equal(codes, TrimToleration(project, exe));
    }

    [Fact]
    public void AFailedEvaluationFailsTheRule()
    {
        var missing = Path.Combine(Path.GetTempPath(), "enclave-no-such-project-" + Guid.NewGuid() + ".csproj");
        var failure = Assert.ThrowsAny<Exception>(() => Evaluate(missing));
        Assert.Contains("dotnet msbuild", failure.Message + failure.InnerException?.Message, StringComparison.Ordinal);
    }

    /// <summary>ReviewV6 #282: a tracked file git reports as binary (i/-text) for its
    /// lone CR still reaches the text scans; a true binary does not.</summary>
    [Fact]
    public void TextScanSeesATrackedFileWithLoneCarriageReturns()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            RunGit(root, "init", "-q");
            File.WriteAllBytes(Path.Combine(root, "bad.cs"), "a\r\r\nb"u8.ToArray());
            File.WriteAllBytes(Path.Combine(root, "bin.dat"), [0x41, 0x00, 0x42]);
            RunGit(root, "add", "bad.cs", "bin.dat");
            var files = TrackedTextFiles(root);
            Assert.Contains("bad.cs", files);
            Assert.DoesNotContain("bin.dat", files);
        }
        finally { DeleteRepository(root); }
    }

    /// <summary>ReviewV8 #282 (I8-7): index entries git reports as i/crlf and i/mixed
    /// reach the text scans. Under the repository's <c>* text=auto</c> a plain add
    /// stores LF, so the test repository marks its files <c>-text</c>: the index then
    /// keeps the bytes as they are.</summary>
    [Fact]
    public void TextScanSeesTrackedCrlfAndMixedFiles()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            RunGit(root, "init", "-q");
            File.WriteAllText(Path.Combine(root, ".gitattributes"), "* -text\n");
            File.WriteAllBytes(Path.Combine(root, "crlf.cs"), "a\r\nb\r\n"u8.ToArray());
            File.WriteAllBytes(Path.Combine(root, "mixed.cs"), "a\r\nb\n"u8.ToArray());
            RunGit(root, "add", ".gitattributes", "crlf.cs", "mixed.cs");
            var eol = GitListing(root, "git", "ls-files --eol -z");
            Assert.NotNull(eol);
            Assert.Contains(eol, entry => entry.StartsWith("i/crlf", StringComparison.Ordinal) && entry.EndsWith("\tcrlf.cs", StringComparison.Ordinal));
            Assert.Contains(eol, entry => entry.StartsWith("i/mixed", StringComparison.Ordinal) && entry.EndsWith("\tmixed.cs", StringComparison.Ordinal));
            var files = TrackedTextFiles(root);
            Assert.Contains("crlf.cs", files);
            Assert.Contains("mixed.cs", files);
        }
        finally { DeleteRepository(root); }
    }

    // Git object files are read-only: clear that before deleting the tree.
    private static void DeleteRepository(string root)
    {
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) { File.SetAttributes(file, FileAttributes.Normal); }
        Directory.Delete(root, true);
    }

    private static void RunGit(string root, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) { start.ArgumentList.Add(arg); }
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, "git " + string.Join(" ", args) + ": " + error);
    }

    /// <summary>ReviewV6 #282 (I6-3): a lone CR (not part of CRLF) makes git treat the
    /// file as binary, stores it with CRLF and shifts every line number Roslyn sees
    /// against the one GitHub shows. CRLF itself is fine on this Windows tree.</summary>
    [Fact]
    public void LiveTextFilesHaveNoLoneCarriageReturns()
    {
        var root = RepositoryRoot();
        var offenders = LiveTextFiles(root)
            .Where(file => HasLoneCarriageReturn(File.ReadAllBytes(file)))
            .Select(file => Path.GetRelativePath(root, file)).Order(StringComparer.Ordinal).ToList();
        Assert.Empty(offenders);
    }

    internal static bool HasLoneCarriageReturn(ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\r' && (i + 1 == bytes.Length || bytes[i + 1] != (byte)'\n')) { return true; }
        }

        return false;
    }

    [Fact]
    public void BlameIgnoreRevsArePureRewrites()
    {
        // ReviewV7 I7-1: a rev in .git-blame-ignore-revs must change nothing but
        // line endings - 0071f58 and 9f6ad6e carried real code and blame silently
        // handed it to other commits. Verified with git's own -w numstat. The history
        // was squashed for the public release, so the file may list no rev at all.
        var root = RepositoryRoot();
        var revs = File.ReadAllLines(Path.Combine(root, ".git-blame-ignore-revs"))
            .Where(line => line.Length > 0 && !line.StartsWith('#'));
        foreach (var rev in revs)
        {
            var start = new ProcessStartInfo("git", $"show --numstat -w --format= {rev}")
            { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
            Assert.DoesNotContain(output.Split('\n'), line => line.Contains('\t'));
        }
    }

    [Fact]
    public void BlameIgnoreFileIsActivated()
    {
        // ReviewV7 I7-7: the file names its own activation and ends with a newline.
        var bytes = File.ReadAllBytes(Path.Combine(RepositoryRoot(), ".git-blame-ignore-revs"));
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.Contains("blame.ignoreRevsFile", System.Text.Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void TextScanCoversProjectAndDataFiles()
    {
        // ReviewV7 I7-4/I7-5: the CR/mojibake scan set reaches project and data
        // files and the Markdown under src/, not only md/cs/ps1 tops.
        var files = LiveTextFiles(RepositoryRoot());
        Assert.Contains(files, file => file.EndsWith("Directory.Build.props"));
        Assert.Contains(files, file => file.EndsWith(".csproj"));
        Assert.Contains(files, file => file.EndsWith("Reclave.slnx"));
        Assert.Contains(files, file => file.EndsWith(".json"));
        Assert.Contains(files, file => file.EndsWith(".py"));
        Assert.Contains(files, file => file.EndsWith("AnalyzerReleases.Shipped.md"));
    }

    [Fact]
    public void TextScanWorksWithoutGit()
    {
        // ReviewV7 I7-6: in a tree with no .git the scans enumerate the disk.
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "a.md"), "# title\n");
            File.WriteAllBytes(Path.Combine(root, "b.cs"), "a\rb"u8.ToArray());
            var files = LiveTextFiles(root);
            Assert.Contains(files, file => file.EndsWith("a.md"));
            Assert.Contains("a.md", FilesystemTrackedFiles(root));
            var cs = Assert.Single(files, file => file.EndsWith("b.cs"));
            Assert.True(HasLoneCarriageReturn(File.ReadAllBytes(cs)));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void TextScanWorksWithoutGitInPath()
    {
        // ReviewV7 I7-6 + #290: no git executable at all (Win32Exception) takes the
        // same filesystem stand-in as a tree with no .git, binaries left out.
        var root = Directory.CreateTempSubdirectory().FullName;
        var missing = "reclave-no-such-git-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(Path.Combine(root, "a.md"), "# title\n");
            File.WriteAllBytes(Path.Combine(root, "b.cs"), "a\rb"u8.ToArray());
            File.WriteAllBytes(Path.Combine(root, "c.png"), [0x89, 0x50]);
            Assert.Equal(["a.md", "b.cs"], TrackedTextFiles(root, missing).Order(StringComparer.Ordinal));
            Assert.Equal(FilesystemTrackedFiles(root).Order(StringComparer.Ordinal), TrackedFiles(root, missing).Order(StringComparer.Ordinal));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void TestAttributesStartOnTheirOwnLine()
    {
        // ReviewV7 N7-5: a closing brace and an attribute on one line slipped in; an
        // attribute starts its own line everywhere in the test sources.
        Assert.Matches(ClosingBraceThenTest(), "    }" + "[Fact]");
        Assert.Matches(ClosingBraceThenTest(), "    } " + "[Theory]");
        Assert.Matches(ClosingBraceThenTest(), "    }  " + "[GraphicsFact]");
        Assert.DoesNotMatch(ClosingBraceThenTest(), "    [Fact]");
        Assert.DoesNotMatch(ClosingBraceThenTest(), "    }" + "[Factor]");
        var root = RepositoryRoot();
        var offenders = LiveTextFiles(root)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal))
            .SelectMany(file => File.ReadLines(file).Select(line => (File: file, Line: line)))
            .Where(item => ClosingBraceThenTest().IsMatch(item.Line))
            .Select(item => Path.GetRelativePath(root, item.File)).Distinct().ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void ConsoleSourcesKeepSinksOwnerAndCliOnlyBorrow()
    {
        // ReviewV6 #286 + #290 (#254, #241, #272, #273 rests): the message-box
        // owner goes through WindowOwner (GameWindow.Handle is an SDL_Window*),
        // the attach decision reads both handle types and restores chosen sinks,
        // the Ctrl+C restore subscribes after the attach, and the viewer borrows
        // its console only once a CLI outcome is certain, with the same restore.
        var root = RepositoryRoot();
        var desktopGame = File.ReadAllText(Path.Combine(root, "src", "Reclave.Desktop", "DesktopGame.cs"));
        Assert.Contains("DisplayModes.WindowOwner(Window.Handle)", desktopGame);
        var attach = File.ReadAllText(Path.Combine(root, "src", "Reclave.Desktop", "ConsoleAttach.cs"));
        Assert.Contains("Decide(HostLog.StandardHandleType", attach);
        Assert.Contains("SetStdHandle(StdOutputHandle, output)", attach);
        Assert.Contains("SetStdHandle(StdErrorHandle, error)", attach);
        Assert.Contains("Console.CancelKeyPress +=", attach);
        // The viewer's dispatch moved from Program.cs to ViewerCli (#286, #241 rest);
        // ViewerCliTests pin which launches attach.
        var viewerCli = File.ReadAllText(Path.Combine(root, "tools", "Reclave.LevelViewer", "ViewerCli.cs"));
        Assert.True(viewerCli.IndexOf("ViewerOptions.Parse", StringComparison.Ordinal) < viewerCli.IndexOf("ConsoleAttach.Ensure()", StringComparison.Ordinal));
        var viewerAttach = File.ReadAllText(Path.Combine(root, "tools", "Reclave.LevelViewer", "ConsoleAttach.cs"));
        Assert.Contains("SetStdHandle(-11, output)", viewerAttach);
        Assert.Contains("SetStdHandle(-12, error)", viewerAttach);
    }

    [Fact]
    public void NetworkBoundaryDocsMatchHelloTiming()
    {
        // ReviewV7 N7-6: no stale accept-tick window in code or docs.
        var root = RepositoryRoot();
        var source = File.ReadAllText(Path.Combine(root, "src", "Reclave.Engine.Server", "ServerNetwork.cs"));
        Assert.Equal(1, source.Split("<summary>Sessions waiting for Hello at once (ReviewV3").Length - 1);
        Assert.DoesNotContain("is read in the accept tick", source);
        var doc = File.ReadAllText(Path.Combine(root, "analysis", "engine", "network.md"));
        Assert.DoesNotContain("Hello \u043E\u0431\u0440\u0430\u0431\u0430\u0442\u044B\u0432\u0430\u0435\u0442\u0441\u044F \u0432 \u0442\u0430\u043A\u0442\u0435", doc);
    }

    [Fact]
    public void HistoryPublishSectionNamesItsPreconditions()
    {
        // ReviewV7 I7-8: the publish check was re-measured on the 28th and its
        // exact command needs vswhere.exe in PATH (ilc fails MSB3073 without it).
        var history = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "history.md"));
        var at = history.IndexOf("## Publish win-x64", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var section = history.Substring(at, Math.Min(5000, history.Length - at));
        Assert.Contains("2026 10 28", section.Split('\n')[0]);
        Assert.Contains("vswhere", section);
    }

    /// <summary>ReviewV3 G-7: no UTF-8-read-as-cp1251 mojibake in sources.</summary>
    [Fact]
    public void SourcesHaveNoDoubleEncodedText()
    {
        var root = RepositoryRoot();
        // ReviewV6 I6-5: the scan is the live tracked text set - analysis notes and the root
        // README included. This file is scanned too: its mojibake literals are written as
        // \u escapes, so the matcher does not see them in its own source.
        var offenders = LiveTextFiles(root)
            .Where(file => ContainsMojibake(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(root, file)).Order(StringComparer.Ordinal).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void LoneCarriageReturnMatcherSeesOnlyLoneCrs()
    {
        Assert.True(HasLoneCarriageReturn("a\rb"u8));
        Assert.True(HasLoneCarriageReturn("a\r\r\nb"u8));
        Assert.True(HasLoneCarriageReturn("a\r"u8));
        Assert.False(HasLoneCarriageReturn("a\r\nb"u8));
        Assert.False(HasLoneCarriageReturn("a\nb"u8));
    }

    /// <summary>Self-check: the mojibake matcher sees the classic cp1251 pairs and passes clean Russian.</summary>
    [Fact]
    public void MojibakeMatcherSeesDoubleEncodedPairs()
    {
        Assert.True(ContainsMojibake("// rpg.md \u0432\u0402\u201D POTION_HEALTH x1,5"));
        Assert.True(ContainsMojibake("\u0420\u0454\u0420\u00B0\u0420\u0454 \u0421\u2021\u0421\u201A\u0420\u0455"));
        Assert.True(ContainsMojibake("\u0420\u0458\u0420\u00B0\u0421\u201A\u0420\u00B5\u0420\u0458\u0420\u00B0\u0421\u201A\u0420\u0451\u0420\u0454\u0420\u00B0 \u0420\u0455\u0421\u0402\u0420\u0451\u0420\u0456\u0420\u0451\u0420\u0405\u0420\u00B0\u0420\u00BB\u0420\u00B0"));
        Assert.False(ContainsMojibake("// rpg.md — POTION_HEALTH x1,5 на лёгкой сложности"));
        // ReviewV4 G4-4: runs catch the distorted words the three bigrams missed.
        Assert.True(ContainsMojibake("\u0421\u2030\u0420\u0451\u0421\u201A")); // shchit
        Assert.True(ContainsMojibake("\u0420\u0455\u0421\u0402\u0421\u0453\u0420\u00B6\u0420\u0451\u0420\u00B5")); // oruzhie
        Assert.True(ContainsMojibake("\u0420\u040E\u0420\u00B5\u0421\u0402\u0420\u0406\u0420\u00B5\u0421\u0402")); // Server
        Assert.True(ContainsMojibake("\u0420\u0459\u0420\u00BB\u0420\u0451\u0420\u00B5\u0420\u045C\u0421\u201A")); // Klient
        Assert.True(ContainsMojibake("\u0420\u045C\u0420\u00B5\u0421\u201A")); // Net
    }

    // UTF-8 decoded as cp1251 and saved again: Cyrillic UTF-8 is two bytes with a 0xD0/0xD1
    // first, so every letter becomes an Er/Es pair with a second byte from the 0x80-0xBF range
    // (see MojibakeRun). Two such pairs in a row never occur in legitimate text; the odd one
    // out is the three-byte em dash, named by its \u escape like every literal here.
    internal static bool ContainsMojibake(string text) =>
        text.Contains("\u0432\u0402", StringComparison.Ordinal)
        || MojibakeRun().IsMatch(text)
        || text.Contains("\u0420\u00B0\u0420", StringComparison.Ordinal)
        || text.Contains("\u0421\u201A\u0420\u0455", StringComparison.Ordinal);

    // ReviewV2 I10: socket tests share the loopback interface, so they run serialized in one collection.
    // The test classes that can open real sockets. A source file counts when it
    // declares tests and forwards `udp` to a Harness factory (`new Harness(..., udp: udp)`,
    // `Create(udp: udp)`, `Harness(2, udp)`), passes `udp: true`, or drives LiteNetLib and
    // LanDiscovery directly. The file name is the class name by convention, checked in the
    // fact below. This rule's own file names the patterns, so it is never scanned.
    internal static string[] UdpSocketTestFiles(string root)
    {
        var directory = Path.Combine(root, "tests", "Reclave.Engine.Tests");
        return [.. Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(file => Path.GetFileName(file) != "RuleTests.cs")
            .Where(file => UsesRealSockets(File.ReadAllText(file)))
            .Order(StringComparer.Ordinal)];
    }

    internal static string[] UdpSocketTestClasses(string root) =>
        [.. UdpSocketTestFiles(root).SelectMany(UdpTestClassesInFile).Order(StringComparer.Ordinal)];

    // Every test class of a socket file counts, not just the one named like the file. Only public classes can hold tests, so private helpers never match.
    internal static string[] UdpTestClassesInFile(string file)
    {
        var text = File.ReadAllText(file);
        var declarations = TestClassDeclaration().Matches(text);
        var names = new List<string>();
        for (var k = 0; k < declarations.Count; k++)
        {
            var start = declarations[k].Index;
            var end = k + 1 < declarations.Count ? declarations[k + 1].Index : text.Length;
            var body = text.Substring(start, end - start);
            if (body.Contains("[Fact", StringComparison.Ordinal) || body.Contains("[Theory", StringComparison.Ordinal))
            {
                names.Add(declarations[k].Groups[1].Value);
            }
        }
        return names.Count > 0 ? [.. names] : [Path.GetFileNameWithoutExtension(file)!];
    }

    internal static bool UsesRealSockets(string text) =>
        DeclaresTests(text)
        && (text.Contains("udp: udp", StringComparison.Ordinal)
            || text.Contains("udp: true", StringComparison.Ordinal)
            || UdpEnabledValue().IsMatch(text)
            || ForwardedUdpHarness.IsMatch(text)
            || text.Contains("LiteNetLibListener", StringComparison.Ordinal)
            || text.Contains("LiteNetLibConnector", StringComparison.Ordinal)
            || text.Contains("LanDiscovery", StringComparison.Ordinal));

    internal static bool DeclaresTests(string text) =>
        text.Contains("[Fact]", StringComparison.Ordinal) || text.Contains("[Theory]", StringComparison.Ordinal)
        || text.Contains("[Fact,", StringComparison.Ordinal) || text.Contains("[Theory,", StringComparison.Ordinal)
        || text.Contains("[Fact(", StringComparison.Ordinal) || text.Contains("[Theory(", StringComparison.Ordinal);

    // `udp: true` without the space, or a forwarded flag under another name (`udp: useUdp`).
    // ReviewV9 I9-7: a brace and the attribute with no space between them slipped past the old pattern.
    [GeneratedRegex(@"\}\s*\[(?:Fact|Theory|GraphicsFact)\b")]
    internal static partial Regex ClosingBraceThenTest();

    [GeneratedRegex(@"\budp\s*:\s*(true|useUdp|udp)\b")]
    private static partial Regex UdpEnabledValue();
    [GeneratedRegex(@"(?m)^\s*public\s+(?:(?:sealed|static|abstract|partial)\s+)*class\s+(\w+)")]
    private static partial Regex TestClassDeclaration();

    // A Harness built with `udp` (or `true`) passed positionally (`Harness(2, udp)
    // `Harness(1, true)`, `Harness(Level(), udp)`): the parameter behind it can open real sockets.
    private static readonly Regex ForwardedUdpHarness = new(@"Harness\((?:[^(),]|\([^()]*\)|,(?!\s*(?:udp|true)\s*\)))*,\s*(udp|true)\s*\)", RegexOptions.Compiled);

    /// <summary>Self-check: the socket-use matchers see forwarded and direct sockets, and let option parsing, word coincidences and helper definitions pass.</summary>
    [Fact]
    public void SocketUseMatchersSeeTheirPatterns()
    {
        Assert.True(UsesRealSockets("[Fact] public void Copies(bool udp) { using var game = new Harness(2, level: [], udp: udp); }"));
        Assert.True(UsesRealSockets("[Theory] public void Copies(bool udp) { using var harness = Harness(2, udp); }"));
        Assert.True(UsesRealSockets("[Fact] public void Answers() { using var listener = new LiteNetLibListener(0, IPAddress.Loopback); }"));
        Assert.False(UsesRealSockets("[Fact] public void UdpClientKeepsPrediction() { var options = DesktopOptions.Parse([\"--connect\", \"127.0.0.1:28001\"]); }"));
        Assert.False(UsesRealSockets("[Fact] public void DustCloudPuffsAreTheOriginalsBitForBit() { }"));
        Assert.False(UsesRealSockets("internal static Harness Harness(int clients = 2, bool udp = false) => null;"));
        Assert.False(UsesRealSockets("[Fact] public void Copies() { using var game = new Harness(2, level: []); }"));
        // ReviewV4 I4-6: positional `true`, nested calls, missing spaces, renamed flags,
        // attributed facts and the second class in a file.
        Assert.True(UsesRealSockets("[Fact] public void Copies(bool udp) { using var harness = Harness(1, true); }"));
        Assert.True(UsesRealSockets("[Fact] public void Copies(bool udp) { using var harness = Harness(Level(), udp); }"));
        Assert.True(UsesRealSockets("[Fact] public void Copies(bool udp) { using var harness = new Harness(0, udp:true); }"));
        Assert.True(UsesRealSockets("[Fact] public void Copies(bool useUdp) { using var harness = new Harness(0, udp: useUdp); }"));
        Assert.True(UsesRealSockets("[Fact(Timeout = 100)] public void Copies(bool udp) { using var harness = new Harness(0, udp: udp); }"));
        Assert.False(UsesRealSockets("[Fact(Timeout = 100)] public void Copies() { using var harness = new Harness(1); }"));
        // ReviewV5 I5-10 (filed under ReviewV4 #250): same-name named argument without a
        // space, and combined attribute lists.
        Assert.True(UsesRealSockets("[Fact] public void Copies(bool udp) { using var harness = new Harness(0, udp:udp); }"));
        Assert.True(UsesRealSockets("[Theory, MemberData(nameof(Cases))] public void Copies(bool udp) { using var harness = Harness(2, udp); }"));
    }

    /// <summary>Self-check: every public test class of a file counts, private helpers never do.</summary>
    [Fact]
    public void UdpTestClassesInFileFindsEveryTestClass()
    {
        var probe = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var two = Path.Combine(probe, "Two.cs");
            // ReviewV4 I4-6: the two-class file the probe writes is actually checked.
            File.WriteAllText(two, "public class First { [Fact] public void A() { } }\npublic class Second { [Fact] public void B() { } }\nprivate sealed class Helper { }");
            var helper = Path.Combine(probe, "Helper.cs");
            File.WriteAllText(helper, "private sealed class Helper { }");
            Assert.Equal(["First", "Second"], UdpTestClassesInFile(two));
            Assert.Equal(["Helper"], UdpTestClassesInFile(helper));
        }
        finally { Directory.Delete(probe, true); }
    }

    /// <summary>ReviewV2 I10: socket tests share the loopback interface, so they run serialized in one collection.</summary>
    [Fact]
    public void UdpTestsRunInASerializedCollection()
    {
        var assembly = typeof(UdpTests).Assembly;
        var expected = UdpSocketTestClasses(RepositoryRoot());
        // The file name stays the class name by convention.
        Assert.All(UdpSocketTestFiles(RepositoryRoot()),
            file => Assert.Contains(Path.GetFileNameWithoutExtension(file), UdpTestClassesInFile(file)));
        Assert.All(expected, name => Assert.NotNull(assembly.GetType($"{typeof(UdpTests).Namespace}.{name}")));
        var collected = assembly.GetTypes()
            .Where(type => type.GetCustomAttributesData().Any(attribute => attribute.AttributeType == typeof(CollectionAttribute)
                && attribute.ConstructorArguments.Any(argument => Equals(argument.Value, UdpCollection.Name))))
            .Select(type => type.Name).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(expected.Order(StringComparer.Ordinal), collected);
        // ReviewV12 T12-9: the text above knows our own names for a socket; what the compiled test classes
        // call tells of the rest.
        var openers = SocketOpeners(assembly).ToList();
        Assert.Contains(nameof(UdpLossTests), openers);
        AssertNone(openers.Except(collected));
        var definitionType = Assert.Single(typeof(UdpTests).Assembly.GetTypes(),
            type => type.GetCustomAttributesData().Any(attribute => attribute.AttributeType == typeof(CollectionDefinitionAttribute)
                && attribute.ConstructorArguments.Any(argument => Equals(argument.Value, UdpCollection.Name))));
        var definitionName = Assert.Single(definitionType.GetCustomAttributesData(),
            attribute => attribute.AttributeType == typeof(CollectionDefinitionAttribute));
        Assert.Equal(UdpCollection.Name, Assert.Single(definitionName.ConstructorArguments).Value);
        var definition = Assert.IsType<CollectionDefinitionAttribute>(Assert.Single(
            definitionType.GetCustomAttributes(typeof(CollectionDefinitionAttribute), inherit: false)));
        Assert.True(definition.DisableParallelization);
    }

    // The test classes whose own code, closures included, makes a socket or one of our owners of one.
    private static IEnumerable<string> SocketOpeners(Assembly assembly)
    {
        HashSet<string> sockets = [.. new[]
        {
            typeof(System.Net.Sockets.Socket), typeof(System.Net.Sockets.UdpClient), typeof(System.Net.Sockets.TcpClient), typeof(System.Net.Sockets.TcpListener),
            typeof(Transport.LiteNetLib.LiteNetLibListener), typeof(Transport.LiteNetLib.LiteNetLibConnector), typeof(Transport.LiteNetLib.LanDiscovery), typeof(Reclave.Server.DedicatedServer),
        }.Select(type => type.FullName!)];
        static Type Outer(Type type) => type.DeclaringType is { } outer ? Outer(outer) : type;
        return CallUsers(assembly.GetTypes().Where(type => Outer(type) is { IsPublic: true } test && test.GetMethods().Any(method => method.IsDefined(typeof(FactAttribute), inherit: false))),
                (owner, member) => member.IsConstructor && sockets.Contains(owner),
                // A harness opens one only when told to; the rule of the text sees who tells it.
                method => !method.GetParameters().Any(parameter => parameter.Name == "udp"))
            .Select(user => user.Split(" -> ")[0]["Reclave.Engine.Tests.".Length..].Split('.', '+')[0]).Distinct();
    }

    /// <summary>Rule 1–3 again, from the project files: every src project references only the layers it may.</summary>
    [Fact]
    public void ProjectReferencesFollowLayers()
    {
        var root = RepositoryRoot();
        var table = Layers.ToDictionary(layer => ShortName(layer.Assembly), layer => layer.Allowed);
        var offenders = new List<string>();
        foreach (var project in Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = ProjectShortName(LoadProject(project), Path.GetFileName(Path.GetDirectoryName(project)!));
            if (name == "Generators") { continue; } // The Roslyn analyzer: PrivateAssets, never ships.
            if (!table.TryGetValue(name, out var allowed)) { offenders.Add($"{name}: no Layers row"); continue; }
            var directory = Path.GetDirectoryName(project)!;
            foreach (var include in ProjectReferenceIncludes(LoadProject(project)))
            {
                var referenced = ProjectPath(directory, include);
                var reference = ProjectShortName(LoadProject(referenced), Path.GetFileName(Path.GetDirectoryName(referenced)!));
                if (!allowed.Contains(reference, StringComparer.Ordinal)) { offenders.Add($"{name} → {reference}"); }
            }
        }

        Assert.Empty(offenders);
    }

    /// <summary>The project-file reading the layer check stands on: AssemblyName wins, the directory names the rest.</summary>
    [Fact]
    public void ProjectReferenceParsingSeesAssemblyNames()
    {
        var renamed = XDocument.Parse("<Project><PropertyGroup><AssemblyName>reclave</AssemblyName></PropertyGroup></Project>");
        Assert.Equal("reclave", ProjectShortName(renamed, "Reclave.Desktop"));
        var plain = XDocument.Parse("<Project><PropertyGroup><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup></Project>");
        Assert.Equal("Engine", ProjectShortName(plain, "Reclave.Engine"));
        var refs = XDocument.Parse("<Project><ItemGroup><ProjectReference Include=\"..\\Reclave.Game\\Reclave.Game.csproj\" /><ProjectReference Include=\"..\\Reclave.Generators\\Reclave.Generators.csproj\" OutputItemType=\"Analyzer\" ReferenceOutputAssembly=\"false\" /></ItemGroup></Project>");
        Assert.Equal(["..\\Reclave.Game\\Reclave.Game.csproj"], ProjectReferenceIncludes(refs));
        // ReviewV6 #280 (I6-1): a reference inside Choose/When or behind a default
        // xmlns is part of the graph too, and unreadable constructs are named.
        var hidden = XDocument.Parse("<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><Choose><When Condition=\"true\"><ItemGroup><ProjectReference Include=\"..\\Reclave.Diagnostics\\Reclave.Diagnostics.csproj\" /></ItemGroup></When></Choose></Project>");
        Assert.Equal(["..\\Reclave.Diagnostics\\Reclave.Diagnostics.csproj"], ProjectReferenceIncludes(hidden));
        Assert.Empty(UnknownProjectConstructs(refs));
        Assert.Equal(["Import shared.props"], UnknownProjectConstructs(XDocument.Parse("<Project><Import Project=\"shared.props\" /></Project>")));
        Assert.Equal(["ProjectReference without Include (X.csproj)"], UnknownProjectConstructs(XDocument.Parse("<Project><ItemGroup><ProjectReference Update=\"X.csproj\" /></ItemGroup></Project>")));
        Assert.Equal(
            Path.GetFullPath(Path.Combine("base", "..", "Reclave.Game", "Reclave.Game.csproj")),
            ProjectPath("base", "..\\Reclave.Game\\Reclave.Game.csproj"));
    }

    private static string ShortName(Assembly assembly)
    {
        var name = assembly.GetName().Name!;
        return name.StartsWith("Reclave.", StringComparison.Ordinal) ? name["Reclave.".Length..] : name;
    }

    internal static string ProjectShortName(XDocument document, string fallbackDirectoryName)
    {
        var assembly = document.Root!.Elements("PropertyGroup").Elements("AssemblyName").FirstOrDefault()?.Value.Trim();
        var full = string.IsNullOrEmpty(assembly) ? fallbackDirectoryName : assembly;
        return full.StartsWith("Reclave.", StringComparison.Ordinal) ? full["Reclave.".Length..] : full;
    }

    // Paths written in project files use backslashes on every OS; the filesystem
    // wants its own separator (ReviewV6 #283, I6-4: the layer check died on Linux).
    internal static string ProjectPath(string directory, string include) =>
        Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar)));

    // Build-time analyzers are not runtime dependencies. References are matched by
    // local name wherever they sit (ReviewV6 #280: Choose/When and a default xmlns
    // used to hide them from the walk).
    internal static string[] ProjectReferenceIncludes(XDocument document) =>
        [.. document.Descendants().Where(element => element.Name.LocalName == "ProjectReference")
            .Where(element => element.Attribute("OutputItemType")?.Value != "Analyzer")
            .Select(element => element.Attribute("Include")?.Value).OfType<string>()];

    /// <summary>Project-file constructs the graph walk cannot read: an imported file
    /// could carry references or properties, and a ProjectReference without Include
    /// (Update/Remove) names nothing here. Either must fail the rule, not pass.</summary>
    internal static string[] UnknownProjectConstructs(XDocument document) =>
        [.. document.Descendants()
            .Where(element => element.Name.LocalName == "Import"
                || element.Name.LocalName == "ProjectReference" && element.Attribute("Include") is null)
            .Select(element => element.Name.LocalName == "Import"
                ? $"Import {element.Attribute("Project")?.Value}"
                : $"ProjectReference without Include ({element.Attribute("Update")?.Value ?? element.Attribute("Remove")?.Value})")];

    private static XDocument LoadProject(string path)
    {
        using var stream = File.OpenRead(path);
        return XDocument.Load(stream);
    }

    // ReviewV4 #238: items, not lines - attribute order and quote style never matter,
    // and only a Compile item whose Include leaves the project counts.
    internal static List<string> RelativeCompileIncludes(XDocument document) =>
        document.Descendants().Where(element => element.Name.LocalName == "Compile")
            .Select(element => element.Attribute("Include")?.Value)
            .OfType<string>()
            .Where(include => include.TrimStart().Replace('\\', '/') is { } path
                && (path == ".." || path.StartsWith("../", StringComparison.Ordinal)))
            .ToList();

    internal static bool IsUnlistedTopLevelScript(string fileName, HashSet<string> allowed) =>
        (fileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".py", StringComparison.OrdinalIgnoreCase))
        && !allowed.Contains(fileName);

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "Reclave.Engine"))) { return directory.FullName; }
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Cannot find the repository root above " + AppContext.BaseDirectory);
    }

    // All of the offenders in the message: xunit cuts a long collection or string short.
    private static void AssertNone(IEnumerable<string> offenders)
    {
        var all = offenders.Order(StringComparer.Ordinal).ToList();
        Assert.True(all.Count == 0, string.Join(Environment.NewLine, all));
    }

    // Our assemblies an assembly references, directly or through others.
    private static IEnumerable<Assembly> Below(Assembly assembly)
    {
        var found = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var pending = new Stack<Assembly>([assembly]);
        while (pending.TryPop(out var next))
        {
            foreach (var reference in next.GetReferencedAssemblies().Where(name => name.Name!.StartsWith("Reclave.", StringComparison.Ordinal)))
            {
                if (!found.ContainsKey(reference.Name!))
                {
                    found[reference.Name!] = Assembly.Load(reference);
                    pending.Push(found[reference.Name!]);
                }
            }
        }

        return found.Values;
    }

    // Static fields that could change, those behind auto-properties and events included; only types
    // the compiler makes (lambda caches and the like) are left out.
    private static List<FieldInfo> MutableStatics(IEnumerable<Type> types, bool arrays = false) =>
    [
        .. types
            .Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute)))
            .SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(field => !field.IsLiteral && (!field.IsInitOnly || !HoldsForGood(arrays && field.FieldType.IsArray ? field.FieldType.GetElementType()! : field.FieldType))),
    ];

    // What a static readonly field keeps unchanged: numbers, enums, the immutable types above with
    // immutable arguments, and structs made only of such values (a readonly field lets no one change
    // a struct in place). Generic definitions outside Immutable (lists, dictionaries) never qualify,
    // even when their arguments would: the container itself can change.
    private static bool HoldsForGood(Type type)
    {
        if (type.IsPrimitive || type.IsEnum) { return true; }
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        if (Immutable.Contains(definition))
        {
            return !type.IsGenericType || type.GetGenericArguments().All(HoldsForGood);
        }

        return type.IsValueType && type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).All(field => HoldsForGood(field.FieldType));
    }

    private const BindingFlags AllMembers = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    // Shared clocks and pools no simulation may read: a server and a client of one process would
    // diverge or share buffers behind the protocol's back. The ban covers the runtime and the
    // shared formats and protocol it stands on.
    private static readonly HashSet<(string Type, string Method)> SharedStateCalls =
    [
        ("System.Random", "get_Shared"),
        ("System.Buffers.ArrayPool`1", "get_Shared"),
        ("System.DateTime", "get_Now"),
        ("System.DateTime", "get_UtcNow"),
        ("System.DateTime", "get_Today"),
        ("System.Environment", "get_TickCount"),
        ("System.Environment", "get_TickCount64"),
        ("System.DateTimeOffset", "get_Now"),
        ("System.DateTimeOffset", "get_UtcNow"),
        ("System.TimeProvider", "get_System"),
        ("System.Guid", "NewGuid"),
        ("System.Guid", "CreateVersion7"),
        // A string seeds its hash anew in every process, and a call of it is compiled as one of Object.
        ("System.Object", "GetHashCode"),
    ];

    // ReviewV9 I9-3: the wall clock of Stopwatch in any form — StartNew, a constructor, Elapsed,
    // GetElapsedTime, GetTimestamp — is the budget rule 7 forbids in a tick; only its constants are not.
    private static readonly HashSet<string> StopwatchConstants = ["get_Frequency", "get_IsHighResolution"];

    // ReviewV11 T11-3: a Random without a seed and the system's random numbers are no better than Random.Shared.
    private static bool IsSharedState(string owner, MethodBase member) =>
        SharedStateCalls.Contains((owner, member.Name))
        || (owner == "System.Diagnostics.Stopwatch" && !StopwatchConstants.Contains(member.Name))
        || owner == "System.Security.Cryptography.RandomNumberGenerator"
        || (owner == "System.Random" && member.IsConstructor && member.GetParameters().Length == 0);

    // Calls the scan forgives, each with its reason — the one call, not all its method makes (ReviewV12
    // T12-7): a save file stamps the user's wall clock, and that stamp never feeds the simulation back.
    private static readonly HashSet<string> SharedStateExcuses =
    [
        "Reclave.Game.Server.GameObject.SaveCampaign -> System.DateTime.get_Now",
        // ReviewV3 №184: очередь loopback берёт общий пул, но не разделяет его: байты копируются
        // внутрь при постановке и наружу при чтении, возврат — после копии наружу, арендованный
        // массив очередь не покидает, непрочитанные остатки забирает GC (двойного возврата нет).
        "Reclave.Transport.LoopbackQueue.TryEnqueue -> System.Buffers.ArrayPool`1.get_Shared",
        "Reclave.Transport.LoopbackQueue.TryDequeue -> System.Buffers.ArrayPool`1.get_Shared",
        // ReviewV9 I9-3: the waits of the network layer (HelloWait, LoadTimeout, SendStall, the rcon
        // lock) are real seconds by design; they close sessions, the tick never reads them, and the
        // tests give their own clock (ServerNetworkOptions.Clock).
        "Reclave.Engine.Server.ServerNetwork..ctor -> System.Diagnostics.Stopwatch.StartNew",
        "Reclave.Engine.Server.ServerNetwork.get_Now -> System.Diagnostics.Stopwatch.get_Elapsed",
        // The number a client has to send back must be unguessable; the simulation never sees it.
        "Reclave.Engine.Server.ServerNetwork.Challenge -> System.Security.Cryptography.RandomNumberGenerator.GetBytes",
        // The name of a temporary file beside the one being written.
        "Reclave.Engine.PlayerPreferences.Save -> System.Guid.NewGuid",
        "Reclave.Formats.Registry.CampaignSave.Save -> System.Guid.NewGuid",
        // The name a player without one gets, once, in the window; it is saved with the settings.
        "Reclave.Game.Client.FrontendWindow.OpenMultiplayer -> System.Random..ctor",
    ];

    /// <summary>Rule 4b: nothing scanned takes a shared clock or pool; anything the IL walk cannot resolve fails loudly.</summary>
    [Fact]
    public void RuntimeTakesNoSharedClocksOrPools() =>
        AssertNone(SharedStateUsers(Runtime.Concat([typeof(Protocol.NetWriter).Assembly, typeof(Formats.Registry.RegistryNode).Assembly, typeof(Transport.IConnection).Assembly]).SelectMany(assembly => assembly.GetTypes()).Where(type => !IsCoverageTracker(type)))
            .Where(user => !SharedStateExcuses.Contains(user)));

    // tests/coverage.ps1 runs the tests over assemblies coverlet has rewritten: it adds a tracker
    // type to each, whose WriteHits and WriteLog stamp its log with DateTime.UtcNow. The tracker is
    // coverlet's and runs at exit, not in a tick; the code it counts is still scanned.
    private static bool IsCoverageTracker(Type type) =>
        type.FullName?.StartsWith("Coverlet.Core.Instrumentation.Tracker.", StringComparison.Ordinal) == true;

    /// <summary>The scan sees shared state through ordinary calls; a seeded Random stays clean.</summary>
    [Fact]
    public void SharedStateScanSeesSharedClocksAndPools()
    {
        var users = SharedStateUsers([typeof(BclSample)]);
        Assert.Contains(users, user => user.Contains("get_Shared"));
        Assert.Contains(users, user => user.Contains("get_UtcNow"));
        Assert.Contains(users, user => user.Contains("GetTimestamp"));
        Assert.Contains(users, user => user.Contains(nameof(BclSample.Budget) + " -> System.Diagnostics.Stopwatch.StartNew"));
        Assert.Contains(users, user => user.Contains(nameof(BclSample.Grouped) + " -> System.Diagnostics.Stopwatch.GetTimestamp"));
        Assert.Contains(users, user => user.Contains(nameof(BclSample.Offset) + " -> System.DateTimeOffset.get_UtcNow"));
        Assert.Contains(users, user => user.Contains(nameof(BclSample.Since) + " -> System.Diagnostics.Stopwatch.GetElapsedTime"));
        Assert.Contains(users, user => user.Contains(nameof(BclSample.Unseeded) + " -> System.Random..ctor"));
        Assert.Contains(users, user => user.Contains(nameof(BclSample.Named) + " -> System.Guid.NewGuid"));
        Assert.Contains(users, user => user.Contains(nameof(BclSample.Drawn) + " -> System.Security.Cryptography.RandomNumberGenerator.GetBytes"));
        Assert.Contains(users, user => user.Contains(nameof(BclSample.Hashed) + " -> System.Object.GetHashCode"));
        Assert.DoesNotContain(users, user => user.Contains(nameof(BclSample.Seeded)));
        Assert.DoesNotContain(users, user => user.Contains(nameof(BclSample.Rate)));
        Assert.DoesNotContain(users, user => user.StartsWith('!'));
    }

    // What each scanned method calls above, as Caller -> Owner.Callee; entries starting with '!'
    // are methods the walk could not resolve, and fail the check on purpose.
    private static List<string> SharedStateUsers(IEnumerable<Type> types) => CallUsers(types, IsSharedState);

    private static List<string> CallUsers(IEnumerable<Type> types, Func<string, MethodBase, bool> wanted, Func<MethodBase, bool>? scanned = null)
    {
        List<string> users = [];
        List<string> unparsed = [];
        foreach (var type in types)
        {
            var methods = type.GetMethods(AllMembers).Cast<MethodBase>().Concat(type.GetConstructors(AllMembers));
            foreach (var method in methods)
            {
                var code = method.GetMethodBody()?.GetILAsByteArray();
                if (code is null || scanned?.Invoke(method) == false) { continue; }
                ScanCalls(method, code, wanted, users, unparsed);
            }
        }

        users.AddRange(unparsed.Select(method => $"!unparsed: {method}"));
        return users;
    }

    private static void ScanCalls(MethodBase method, byte[] code, Func<string, MethodBase, bool> wanted, List<string> users, List<string> unparsed)
    {
        var declaring = method.DeclaringType;
        var caller = $"{declaring!.FullName}.{method.Name}";
        var offset = 0;
        while (offset < code.Length)
        {
            short value = code[offset++];
            if (value == 0xFE) { value = (short)(0xFE00 | code[offset++]); }
            if (!OperandOf.TryGetValue(value, out var kind)) { unparsed.Add(caller); return; }
            // ReviewV9 I9-3: a constructor (newobj) and a method group (ldftn, ldvirtftn) reach the
            // clock as surely as a call.
            if (value == OpCodes.Call.Value || value == OpCodes.Callvirt.Value || value == OpCodes.Newobj.Value
                || value == OpCodes.Ldftn.Value || value == OpCodes.Ldvirtftn.Value)
            {
                if (offset + 4 > code.Length) { unparsed.Add(caller); return; }
                var token = BitConverter.ToInt32(code, offset);
                try
                {
                    var typeArguments = declaring!.IsGenericType ? declaring.GetGenericArguments() : null;
                    var methodArguments = method is MethodInfo generic && generic.IsGenericMethod ? generic.GetGenericArguments() : null;
                    if (method.Module.ResolveMember(token, typeArguments, methodArguments) is MethodBase called
                        && called.DeclaringType is { } owner)
                    {
                        var definition = owner.IsGenericType ? owner.GetGenericTypeDefinition() : owner;
                        if (wanted(definition.FullName ?? "", called))
                        {
                            users.Add($"{caller} -> {definition.FullName}.{called.Name}");
                        }
                    }
                }
                catch (Exception error) when (error is ArgumentException or MemberAccessException or InvalidOperationException or TypeLoadException)
                {
                    unparsed.Add(caller);
                    return;
                }
            }
            else if (value == OpCodes.Calli.Value) { unparsed.Add(caller); return; }
            var size = kind switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineI or OperandType.ShortInlineVar or OperandType.ShortInlineBrTarget => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(code, offset)),
                _ => 4,
            };
            if (size < 0 || offset + size > code.Length) { unparsed.Add(caller); return; }
            offset += size;
        }
    }

    private static readonly Dictionary<short, OperandType> OperandOf = BuildOperandMap();

    private static Dictionary<short, OperandType> BuildOperandMap()
    {
        Dictionary<short, OperandType> map = [];
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is OpCode code) { map[code.Value] = code.OperandType; }
        }

        return map;
    }

    // What MutableStatics has to catch — a static auto-property and a static event — and what it
    // lets pass: a struct of numbers that nothing can change.
    private static class StaticsSample
    {
        public static int Counter { get; set; }

        public static event Action? Changed;

        public static Matrix4x4 Identity { get; } = Matrix4x4.Identity;

        public static readonly ImmutableArray<int> GoodNumbers = [1, 2, 3];

        public static readonly FrozenSet<string> GoodNames = FrozenSet.ToFrozenSet(["sky"]);

        public static readonly ImmutableArray<List<int>> BadNumbers = [new List<int>()];

        public static readonly FrozenDictionary<string, List<int>> BadLookup = FrozenDictionary.ToFrozenDictionary(new Dictionary<string, List<int>> { ["sky"] = [] });

        public static void Raise() => Changed?.Invoke();
    }

    // What SharedStateUsers has to catch — shared clocks and pools — and what it lets pass: a
    // seeded Random and pure time math over an explicit stamp.
    private static class BclSample
    {
        public static int Shared() => Random.Shared.Next();

        public static int Seeded() => new Random(7).Next();

        // ReviewV11 T11-3: the sources the ban did not know.
        public static int Unseeded() => new Random().Next();

        public static Guid Named() => Guid.NewGuid();

        public static byte[] Drawn() => System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);

        public static int Hashed(string name) => name.GetHashCode();

        public static long Stamped() => DateTime.UtcNow.Ticks;

        public static long Ticked() => Stopwatch.GetTimestamp();

        // ReviewV9 I9-3: what the scan missed — a budget, a method group, the offset clock, an elapsed time.
        public static bool Budget() => Stopwatch.StartNew().Elapsed < TimeSpan.FromMilliseconds(2.5);

        public static Func<long> Grouped() => Stopwatch.GetTimestamp;

        public static long Offset() => DateTimeOffset.UtcNow.Ticks;

        public static TimeSpan Since(long start) => Stopwatch.GetElapsedTime(start);

        public static long Rate() => Stopwatch.Frequency;
    }
}
