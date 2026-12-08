using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using Reclave.Engine.Physics;
using Reclave.Formats.Animations;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Sounds;
using Reclave.Formats.Worlds;

namespace Reclave.Engine;

/// <summary>
/// Files of the install, cached for the current world and shared by the server and the clients
/// in it, like the original's CWorldDataCore (analysis/engine/resources.md): once loaded they never
/// change, and each side keeps its own numbers for them (<see cref="MapResources"/>). Paths are
/// relative to Sbz1, '\' or '/', and ignore case. What is missing or broken comes back as null.
/// </summary>
public sealed class ResourceManager
{
    private readonly Dictionary<string, World?> _worlds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XmdModel?> _models = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XmdModel?> _modelsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AnimationList?> _animationLists = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AnimationSet?> _animationSets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dialogue?> _dialogues = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _fileHashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ProceduralModelBounds?> _proceduralBounds = new(StringComparer.Ordinal);
    private string? _preparedFor;
    private readonly ConditionalWeakTable<object, object> _providedResources = new();
    private TemplateLibrary? _templates;
    private TemplateLibrary? _rpgTemplates;
    private PresentationSettings? _presentation;

    public ResourceManager(string sbz1Directory)
    {
        Sbz1Directory = sbz1Directory;
    }

    /// <summary>A manager with templates of its own instead of the install's (tests, tools).</summary>
    public ResourceManager(string sbz1Directory, TemplateLibrary templates, TemplateLibrary? rpgTemplates = null)
        : this(sbz1Directory)
    {
        _templates = templates;
        _rpgTemplates = rpgTemplates;
    }

    public string Sbz1Directory { get; }

    /// <summary>
    /// ReviewV1 #102: where a skipped resource is reported - an unreadable file that loads as
    /// absent, a template include with no file. Null keeps them quiet (tests, tools).
    /// </summary>
    public Action<string>? Log { get; init; }

    public PresentationSettings Presentation => _presentation ??= PresentationSettings.Load(Sbz1Directory);

    /// <summary>The object templates of Sbz1\registry\Sv.xrg, loaded on first use.</summary>
    public TemplateLibrary Templates => _templates ??= TemplateLibrary.Load(Sbz1Directory, log: Log);

    /// <summary>
    /// The RPG templates of Sv.xrg's <c>rpgtemplates</c> block — items, weapons, characteristics that
    /// RPGOBJECT keys create (analysis/gameplay/rpg.md) —, loaded on first use; none without an install.
    /// </summary>
    public TemplateLibrary RpgTemplates => _rpgTemplates ??= TryRead(() => TemplateLibrary.Load(Sbz1Directory, "rpgtemplates", Log)) ?? TemplateLibrary.FromNodes([]);

    /// <summary>An animation list by its ANIMLIST name: Sbz1\Anim\name.xrg with its bases.</summary>
    public AnimationList? GetAnimationList(string name)
    {
        name = name.Trim();
        if (!_animationLists.TryGetValue(name, out var list))
        {
            list = name.Length > 0 && FindPath("Anim") is { } directory && Directory.Exists(directory)
                ? TryRead(() => AnimationList.Load(directory, name))
                : null;
            _animationLists[name] = list;
        }

        return list;
    }

    /// <summary>An animation set by its file under Sbz1\Anim, without the extension.</summary>
    public AnimationSet? GetAnimationSet(string file)
    {
        file = file.Trim();
        if (!_animationSets.TryGetValue(file, out var set))
        {
            set = file.Length > 0 && FindFile(Path.Combine("Anim", file + ".xsa")) is { } path ? TryRead(() => AnimationSet.Open(path)) : null;
            _animationSets[file] = set;
        }

        return set;
    }

    /// <summary>A dialogue by its DIALOGUE name: Sbz1\Dialogues\name.xrg with its parents, or null.</summary>
    public Dialogue? GetDialogue(string name)
    {
        name = name.Trim();
        if (!_dialogues.TryGetValue(name, out var dialogue))
        {
            dialogue = LoadDialogue(name);
            _dialogues[name] = dialogue;
        }

        return dialogue;
    }

    // The read's closure lives here (archive issue #242): captured in GetDialogue, its display class
    // was made on every call, a cached hit's included - the client asks each frame for each speaker.
    private Dialogue? LoadDialogue(string name) =>
        name.Length > 0 && FindPath("Dialogues") is { } directory && Directory.Exists(directory)
            ? TryRead(() => Dialogue.Load(directory, name))
            : null;

    /// <summary>A dialogue of its own under its name, instead of the install's (tests).</summary>
    public void AddDialogue(string name, Dialogue dialogue) { _dialogues[name] = dialogue; _providedResources.GetOrCreateValue(dialogue); }

    /// <summary>An animation list of its own under its name, instead of the install's (tests).</summary>
    public void AddAnimationList(string name, AnimationList list) { _animationLists[name] = list; _providedResources.GetOrCreateValue(list); }

    /// <summary>An animation set of its own under a file name of Sbz1\Anim, instead of the install's (tests).</summary>
    public void AddAnimationSet(string file, AnimationSet set) { _animationSets[file] = set; _providedResources.GetOrCreateValue(set); }

    /// <summary>The file at a path relative to Sbz1, or null.</summary>
    public string? FindFile(string relativePath) => FindPath(relativePath) is { } path && File.Exists(path) ? path : null;

    /// <summary>
    /// The local box of a model by its resource name, as Model_Set takes it for the visibility box
    /// (GC:10029B60): a world's BSP model (<c>BSP:</c>) by its vertices, an .xmd by its first level, a
    /// procedural model (<c>CTM:</c>) by its class and parameters without an animation state
    /// (<see cref="ProceduralBounds"/>); null for anything else.
    /// </summary>
    public Box3? ModelBounds(string name)
    {
        if (name.Length < 4)
        {
            return null;
        }

        switch (ResourceNames.ClassOf(name))
        {
            case ResourceClass.Custom:
                return ProceduralBounds(name)?.Box(ModelBoundsState.None);
            case ResourceClass.Bsp when GetBsp(name) is { Vertices.Count: > 0 } bsp:
                var min = new System.Numerics.Vector3(float.MaxValue);
                var max = new System.Numerics.Vector3(float.MinValue);
                foreach (var vertex in bsp.Vertices)
                {
                    min = System.Numerics.Vector3.Min(min, vertex);
                    max = System.Numerics.Vector3.Max(max, vertex);
                }

                return new Box3(min, max);
            case ResourceClass.Xmd when GetXmd(name) is { Levels.Count: > 0 } xmd:
                return new Box3(xmd.Levels[0].BoundsMin, xmd.Levels[0].BoundsMax);
            default:
                return null;
        }
    }

    /// <summary>
    /// The box of a procedural model (<c>CTM:Class:parameters</c>), parsed once per name; null for
    /// another resource or a class without a box (<see cref="ProceduralModelBounds.Of"/>).
    /// </summary>
    public ProceduralModelBounds? ProceduralBounds(string name)
    {
        if (name.Length < 4 || ResourceNames.ClassOf(name) != ResourceClass.Custom)
        {
            return null;
        }

        if (!_proceduralBounds.TryGetValue(name, out var bounds))
        {
            bounds = ProceduralModelBounds.Of(ResourceNames.Rest(name));
            _proceduralBounds[name] = bounds;
        }

        return bounds;
    }

    /// <summary>The path of a world file under Sbz1, as World and Precache name it: <c>Worlds\file</c>, .xw added when there is no extension.</summary>
    public static string WorldPath(string file) => @"Worlds\" + (Path.HasExtension(file) ? file : file + ".xw").Replace('/', '\\');

    /// <summary>
    /// The hash of a file under Sbz1 — the first eight bytes of its SHA-256, little-endian; 0 when the
    /// file is missing or cannot be read —, computed once (protocol 6: World and Precache carry them,
    /// and the client leaves when its own files differ).
    /// </summary>
    public ulong FileHash(string relativePath)
    {
        var key = relativePath.Replace('/', '\\');
        if (!_fileHashes.TryGetValue(key, out var hash))
        {
            hash = FindFile(key) is { } path ? TryHash(path) : 0;
            _fileHashes[key] = hash;
        }

        return hash;
    }

    /// <summary>A hash of its own for a file under Sbz1, instead of the install's (tests).</summary>
    public void AddFileHash(string relativePath, ulong hash) => _fileHashes[relativePath.Replace('/', '\\')] = hash;

    /// <summary>
    /// The files the shared code of both sides reads for resources 1 … <paramref name="count"/> − 1
    /// (Precache, protocol 6; docs/plans/stage-4-network.md, fork 4): the world files of BSP and XWD
    /// resources — prefabs, paths —, Models\*.xmd, Anim\*.xsa, and Anim\*.xrg of an animation list
    /// with its bases; each once, in the order the resources first name them. Sounds, textures,
    /// dialogues and templates are left out: the language changes some of them, and the shared code
    /// reads none.
    /// </summary>
    public List<string> ResourceFiles(MapResources resources, int count)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var number = 1; number < Math.Min(count, resources.Count); number++)
        {
            var rest = ResourceNames.Rest(resources.NameOf(number));
            switch (resources.ClassOf(number))
            {
                case ResourceClass.Bsp or ResourceClass.WorldData:
                    var colon = rest.LastIndexOf(':');
                    Add(WorldPath(colon > 0 ? rest[..colon] : rest));
                    break;
                case ResourceClass.Xmd:
                    var part = rest.IndexOf(':', StringComparison.Ordinal);
                    Add(@"Models\" + (part < 0 ? rest : rest[..part]).Trim() + ".xmd");
                    break;
                case ResourceClass.Animation:
                    Add(@"Anim\" + rest.Trim() + ".xsa");
                    break;
                case ResourceClass.AnimationList:
                    foreach (var name in GetAnimationList(rest)?.Chain ?? [rest.Trim()])
                    {
                        Add(@"Anim\" + name + ".xrg");
                    }

                    break;
                default:
                    break;
            }
        }

        return files;

        void Add(string path)
        {
            path = path.Replace('/', '\\');
            if (path.Length > 0 && seen.Add(path))
            {
                files.Add(path);
            }
        }
    }

    // A file or directory at a path relative to Sbz1, each part matched ignoring case, or null; a
    // path that would leave Sbz1 — a part "." or "..", a drive — is none (names come from the server
    // and from rcon).
    private string? FindPath(string relativePath)
    {
        var path = Sbz1Directory;
        foreach (var part in relativePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or ".." || part.Contains(':', StringComparison.Ordinal))
            {
                return null;
            }

            var next = Path.Combine(path, part);
            if (!File.Exists(next) && !Directory.Exists(next))
            {
                next = Directory.Exists(path)
                    ? Directory.EnumerateFileSystemEntries(path).FirstOrDefault(entry => string.Equals(Path.GetFileName(entry), part, StringComparison.OrdinalIgnoreCase))
                    : null;
                if (next is null)
                {
                    return null;
                }
            }

            path = next;
        }

        return path;
    }

    /// <summary>Проверяет наличие карты без чтения её геометрии до выгрузки старой.</summary>
    public bool HasWorld(string file)
    {
        var name = Path.HasExtension(file) ? file : file + ".xw";
        return _worlds.TryGetValue(name, out var world) && world is not null || FindFile(WorldPath(file)) is not null;
    }

    /// <summary>Читает карту по требованию; проверка наличия HasWorld не загружает её данные.</summary>
    public World? GetWorld(string file)
    {
        file = Path.HasExtension(file) ? file : file + ".xw";
        if (!_worlds.TryGetValue(file, out var world))
        {
            world = FindFile(Path.Combine("Worlds", file)) is { } path ? TryRead(() => World.Open(path)) : null;
            _worlds[file] = world;
        }

        return world;
    }

    /// <summary>A world of its own under a file name of Sbz1\Worlds, instead of the install's (tests, tools).</summary>
    public void AddWorld(string file, World world) { _worlds[Path.HasExtension(file) ? file : file + ".xw"] = world; _providedResources.GetOrCreateValue(world); }

    /// <summary>Убирает файловые ресурсы старого мира; уже подготовленная новая карта и явно заданные ресурсы остаются.
    /// Повторный вызов для того же мира ничего не делает: на хосте сервер и клиент делят кэши.</summary>
    public void ReleaseWorldResources(string nextWorld)
    {
        var keep = (Path.HasExtension(nextWorld) ? nextWorld : nextWorld + ".xw").Replace('/', '\\');
        if (_preparedFor is not null && keep.Equals(_preparedFor, StringComparison.OrdinalIgnoreCase)) { return; }
        _preparedFor = keep;
        foreach (var (name, world) in _worlds.ToArray())
        {
            if (!name.Replace('/', '\\').Equals(keep, StringComparison.OrdinalIgnoreCase)
                && (world is null || !_providedResources.TryGetValue(world, out _))) { _worlds.Remove(name); }
        }
        Release(_models); Release(_modelsByName); Release(_animationLists); Release(_animationSets); Release(_dialogues);
        _proceduralBounds.Clear();

        void Release<T>(Dictionary<string, T?> cache) where T : class
        {
            foreach (var (name, value) in cache.ToArray())
            { if (value is null || !_providedResources.TryGetValue(value, out _)) { cache.Remove(name); } }
        }
    }

    /// <summary>A BSP model by its resource name, <c>BSP:file.xw:n</c> (n = 0 when left out).</summary>
    public BspModel? GetBsp(string name)
    {
        var rest = ResourceNames.Rest(name);
        var colon = rest.LastIndexOf(':');
        var index = 0;
        if (colon > 0 && int.TryParse(rest.AsSpan(colon + 1), out var parsed))
        {
            index = parsed;
            rest = rest[..colon];
        }

        return GetWorld(rest) is { } world && index >= 0 && index < world.Models.Count ? world.Models[index] : null;
    }

    /// <summary>An .xmd by its resource name, <c>XMD:path</c>: Sbz1\Models\path.xmd; a part after ':' is not the path.</summary>
    public XmdModel? GetXmd(string name)
    {
        // ReviewV4 #242 (#151): drawn models resolve their .xmd on every frame (a LOD
        // level, a skeleton), and cutting the name (Rest, the part before a second colon)
        // allocated two strings a call - the answer is kept by the full name instead.
        if (_modelsByName.TryGetValue(name, out var model))
        {
            return model;
        }

        var rest = ResourceNames.Rest(name);
        var colon = rest.IndexOf(':', StringComparison.Ordinal);
        var path = (colon < 0 ? rest : rest[..colon]).Trim();
        if (!_models.TryGetValue(path, out model))
        {
            model = path.Length > 0 && FindFile(Path.Combine("Models", path + ".xmd")) is { } file ? TryRead(() => XmdModel.Open(file, allLevels: true)) : null;
            _models[path] = model;
        }

        _modelsByName[name] = model;
        return model;
    }

    /// <summary>An XMD model of its own under a resource name, instead of the install's (tests).</summary>
    public void AddXmd(string name, XmdModel model)
    {
        var rest = ResourceNames.Rest(name);
        var colon = rest.IndexOf(':', StringComparison.Ordinal);
        _models[(colon < 0 ? rest : rest[..colon]).Trim()] = model;
        _modelsByName[name] = model;
        _providedResources.GetOrCreateValue(model);
    }

    private static ulong TryHash(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(stream, digest);
            return BinaryPrimitives.ReadUInt64LittleEndian(digest);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    // A broken or unreadable file loads as absent, as the original goes on without it, but the
    // reason reaches Log (ReviewV1 #102: this catch used to be silent).
    private T? TryRead<T>(Func<T> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or EndOfStreamException)
        {
            Log?.Invoke($"Resource skipped ({typeof(T).Name}): {e.Message}");
            return null;
        }
    }
}
