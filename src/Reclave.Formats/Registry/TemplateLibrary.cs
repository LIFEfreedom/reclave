using System.Numerics;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Registry;

/// <summary>An object the engine creates: its keys after template evaluation and its world matrix.</summary>
public sealed record SpawnedObject(RegistryNode Keys, Matrix4x4 Transform)
{
    /// <summary>The CLASSNAME the object is created with: a CWObject class name for a resolved template.</summary>
    public string ClassName => Keys.GetValue("CLASSNAME") ?? "";
}

/// <summary>
/// The object templates of the server registry: the top-level nodes of the files that
/// Sbz1\registry\Sv.xrg includes in its <c>*templates</c> block (or, for RPG items, its
/// <c>*rpgtemplates</c> block). An object's CLASSNAME names a
/// template, whose <c>classname</c> may name another one, down to a CWObject class name. The
/// evaluation and spawning rules are the engine's; see analysis/formats/level-objects.md.
/// </summary>
public sealed class TemplateLibrary
{
    private const int MaxDepth = 32;

    private readonly Dictionary<string, RegistryNode> _templates;

    private TemplateLibrary(Dictionary<string, RegistryNode> templates) => _templates = templates;

    public int Count => _templates.Count;

    /// <summary>One line per include <see cref="Load"/> skipped; empty for other libraries.</summary>
    public IReadOnlyList<string> Failures { get; private init; } = [];

    /// <summary>Template names in registry order.</summary>
    public IEnumerable<string> Names => _templates.Keys;

    /// <summary>
    /// Loads the templates of an install's Sbz1 directory: the object templates of the
    /// <c>*templates</c> block, or with <paramref name="block"/> <c>rpgtemplates</c> the items, weapons
    /// and characteristics that RPGOBJECT keys create (analysis/gameplay/rpg.md), which chain and
    /// evaluate the same way. An include puts the file's top-level nodes in place of the directive
    /// (CRegistry_Dynamic::XRG_AddParseKey, MSystem.dll 100AC810) and a lookup finds the first node
    /// of a name, so the first template of a name wins.
    /// </summary>
    /// <remarks>
    /// ReviewV1 #102: an include that names no file is skipped, as the original skips it, but not
    /// silently: its line goes to <see cref="Failures"/> and to <paramref name="log"/>.
    /// </remarks>
    public static TemplateLibrary Load(string sbz1Directory, string block = "templates", Action<string>? log = null)
    {
        var registry = DataPath.Find(sbz1Directory, "registry") ?? Path.Combine(sbz1Directory, "registry");
        var server = RegistryText.Load(DataPath.Find(registry, "Sv.xrg") ?? Path.Combine(registry, "Sv.xrg"));
        var templates = new Dictionary<string, RegistryNode>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<string>();
        foreach (var include in server.Find(block)?.FindAll("include") ?? [])
        {
            var path = DataPath.Find(registry, include.Value) ?? Path.Combine(registry, include.Value);
            if (!File.Exists(path))
            {
                var line = $"Template include skipped, no such file: {path}";
                failures.Add(line);
                log?.Invoke(line);
                continue;
            }

            foreach (var template in RegistryText.Load(path).Children)
            {
                templates.TryAdd(template.Key, template);
            }
        }

        return new TemplateLibrary(templates) { Failures = failures };
    }

    /// <summary>Templates given as nodes, the first of a name winning, as in <see cref="Load"/> (synthetic worlds, tests).</summary>
    public static TemplateLibrary FromNodes(IEnumerable<RegistryNode> templates)
    {
        var library = new Dictionary<string, RegistryNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var template in templates)
        {
            library.TryAdd(template.Key, template);
        }

        return new TemplateLibrary(library);
    }

    public RegistryNode? Find(string name) => _templates.GetValueOrDefault(name);

    /// <summary>The object's CLASSNAME followed through templates; the last name is the object class.</summary>
    public List<string> Chain(RegistryNode obj)
    {
        var chain = new List<string> { obj.GetValue("CLASSNAME") ?? "" };
        while (chain.Count < MaxDepth && Find(chain[^1]) is { } template &&
               template.GetValue("classname") is { Length: > 0 } next && !chain.Contains(next, StringComparer.OrdinalIgnoreCase))
        {
            chain.Add(next);
        }

        return chain;
    }

    /// <summary>
    /// The object's keys over its templates' (CRegistry_Dynamic::EvalTemplate_r, MSystem.dll
    /// 100AC3F0). If CLASSNAME names a template, the template is evaluated first and the object's
    /// keys are copied over it: a key the template has takes the object's value unless that value
    /// is empty, and blocks merge key by key; other keys are added at the end. CLASSNAME ends up as
    /// the last name of the chain. At the end of the chain each block with children is evaluated
    /// the same way (the $MODEL, $LIGHT objects of a template). The input is not changed.
    /// </summary>
    /// <exception cref="InvalidDataException">The templates nest deeper than 32 or grow past <see cref="MaxNodes"/> nodes.</exception>
    public RegistryNode Evaluate(RegistryNode obj)
    {
        var budget = MaxNodes;
        return Evaluate(obj, 0, ref budget);
    }

    /// <summary>
    /// ReviewV9 F9-6: nodes one <see cref="Evaluate(RegistryNode)"/> or <see cref="Spawn"/> may copy.
    /// A block naming a template is that template whole, so templates whose blocks name others
    /// twice each grow exponentially with the depth (11 levels: 2.8 million nodes, 323 MB). The
    /// game's largest spawn copies 216 nodes (xdfdump spawn-check, rpg-check, effect-check and
    /// model-check over the install, 2026-11-28); the limit is some 300 times that, a few MB.
    /// </summary>
    public const int MaxNodes = 1 << 16;

    /// <summary>
    /// The objects CWorld_ServerCore::Object_Create (GameWorld.dll 100B68E0) creates for a level
    /// object, in creation order. An object whose CLASSNAME is not a template is created as it is.
    /// A template instance is evaluated, and every block of the result with its own CLASSNAME
    /// becomes an object too, its ORIGIN and angles taken relative to its parent (100D7540); the
    /// instance comes first. Objects whose CLASSNAME stays the template name (a chain without a
    /// class) are not created.
    /// </summary>
    public List<SpawnedObject> Spawn(RegistryNode obj)
    {
        var className = obj.GetValue("CLASSNAME");
        if (className is null)
        {
            return [];
        }

        if (Find(className) is null)
        {
            return [new SpawnedObject(obj.Clone(), ObjectPlacement.FromKeys(obj))];
        }

        var spawned = new List<SpawnedObject>();
        var budget = MaxNodes;
        SpawnTemplate(obj, spawned, 0, ref budget);
        spawned.Reverse();
        spawned.RemoveAll(o => string.Equals(o.ClassName, className, StringComparison.OrdinalIgnoreCase));
        return spawned;
    }

    private RegistryNode Evaluate(RegistryNode node, int depth, ref int budget)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException($"Template evaluation of '{node.Key}' nests deeper than {MaxDepth}.");
        }

        Spend(node, ref budget);
        var result = node.Clone();
        var template = result.GetValue("CLASSNAME") is { } className ? Find(className) : null;
        if (template is null)
        {
            for (var i = 0; i < result.Children.Count; i++)
            {
                if (result.Children[i].Children.Count > 0)
                {
                    result.SetChild(i, Evaluate(result.Children[i], depth + 1, ref budget));
                }
            }

            return result;
        }

        if (ReferenceEquals(template, node))
        {
            throw new InvalidDataException($"Infinite inheritance in template '{node.Key}'.");
        }

        var evaluated = Evaluate(template, depth + 1, ref budget);
        var baseClass = evaluated.GetValue("CLASSNAME") ?? "";
        CopyDir(evaluated, result, ref budget);
        if (baseClass.Length > 0)
        {
            evaluated.SetValue("CLASSNAME", baseClass);
        }

        return evaluated;
    }

    /// <summary>CRegistry_Dynamic::CopyDir(source, recursive) (MSystem.dll 100A9230).</summary>
    internal static void CopyDir(RegistryNode target, RegistryNode source)
    {
        var budget = int.MaxValue;
        CopyDir(target, source, ref budget);
    }

    private static void CopyDir(RegistryNode target, RegistryNode source, ref int budget)
    {
        target.Key = source.Key;
        if (source.Value.Length > 0)
        {
            target.Value = source.Value;
        }

        foreach (var child in source.Children)
        {
            var index = target.IndexOf(child.Key);
            if (index < 0)
            {
                Spend(child, ref budget);
                target.Add(child.Clone());
            }
            else
            {
                CopyDir(target.Children[index], child, ref budget);
            }
        }
    }

    // Takes a copy of the node from the budget, counting no further than the budget reaches.
    private static void Spend(RegistryNode node, ref int budget)
    {
        var left = budget;
        Count(node, ref left);
        if (left < 0)
        {
            throw new InvalidDataException($"Template evaluation of '{node.Key}' copies more than {MaxNodes} nodes.");
        }

        budget = left;

        static void Count(RegistryNode node, ref int left)
        {
            if (--left < 0)
            {
                return;
            }

            foreach (var child in node.Children)
            {
                Count(child, ref left);
                if (left < 0)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// GameWorld.dll 100D7540: the evaluated object comes after the objects of its blocks, which are
    /// placed with their own matrix times the parent's and spawned the same way. The engine also
    /// adds blocks whose name starts with OBJECT a second time, unplaced; no data has such blocks,
    /// so that is left out.
    /// </summary>
    private void SpawnTemplate(RegistryNode keys, List<SpawnedObject> spawned, int depth, ref int budget)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException($"Template objects of '{keys.Key}' nest deeper than {MaxDepth}.");
        }

        var evaluated = Evaluate(keys, 0, ref budget);
        var matrix = ObjectPlacement.FromKeys(evaluated);
        foreach (var child in evaluated.Children)
        {
            if (child.Find("CLASSNAME") is not null)
            {
                SpawnTemplate(ObjectPlacement.WithMatrix(child, ObjectPlacement.FromKeys(child) * matrix), spawned, depth + 1, ref budget);
            }
        }

        spawned.Add(new SpawnedObject(evaluated, matrix));
    }
}
