using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using Reclave.Protocol;

namespace Reclave.Engine;

/// <summary>
/// Resource classes by the three letters of a resource name, numbered as the original registers
/// them (GameWorld.dll 1009A130; analysis/engine/resources.md §Имя ресурса).
/// </summary>
[WireFormat]
public enum ResourceClass : byte
{
    Dll = 0,
    Class = 1,
    Bsp = 2,
    Xmd = 3,
    Custom = 4,
    CustomFile = 5,
    Animation = 6,
    Xtc = 7,
    Sound = 8,
    WorldIndex = 9,
    Surface = 10,
    Registry = 11,
    Font = 12,
    WorldData = 13,
    Template = 14,
    NavigationGrid = 15,
    Bsp2 = 16,
    AnimationList = 17,
    Dialogue = 18,
    NavigationGraph = 19,
}

/// <summary>Full resource names <c>PRE:rest</c>; case never matters.</summary>
public static class ResourceNames
{
    private static readonly ImmutableArray<string> Prefixes =
        ["DLL", "CLS", "BSP", "XMD", "CTM", "CMF", "ANM", "XTC", "SND", "XWI", "SUR", "XRG", "XFC", "XWD", "TPL", "XWG", "XW2", "ANL", "DLG", "XNG"];

    /// <summary>
    /// Classes of procedural models (CXR_Model_* in the MRTC registries of MXR.dll and
    /// GameClasses.dll): a model name whose part before ':' names one of them is a CTM resource.
    /// </summary>
    private static readonly FrozenSet<string> ProceduralModels = FrozenSet.ToFrozenSet(
    [
        // MXR.dll
        "BSP", "CurvedSolid", "Flare", "FogVolume", "Multi", "Sky", "Sprite", "TriangleMesh",

        // GameClasses.dll
        "Blizzard", "BloodSpurt", "BoltTrail", "Butterfly", "ClothTest", "CrossHair", "DavidTest", "Debris", "DebrisTest", "Disc",
        "DoubleTrail", "DustCloud", "DynLight", "Electric", "ExpandRing", "ExpandSphere", "Explosion", "Fire", "FireSphere",
        "FireTorch", "Flames", "FlameTounge", "Fuse", "FuseSparks", "Glimmer", "Glimmer2", "IceTounge", "InstantTrail",
        "LeafDripper", "LightningSphere", "Line", "MagicTrail", "Number", "Particles", "Particles2", "ParticlesOpt",
        "Particles_Blood", "Particles_Explosion", "Particles_Explosion2", "Particles_Explosion2b", "Particles_FireWall",
        "Particles_InfernoFlare", "Particles_SmallFire", "Particles_Sparkles", "Particles_Teleporter", "Particles_TorchFire",
        "PhysicsPrim", "Rail", "RocketDebris", "ShockWave", "Smoke", "SpeedTrail", "Sphere", "Sprite2", "SurfaceDebris",
        "TeleportSuck", "TraceLight2", "Trail", "VolumeFire", "WaterTile", "WaterTile2", "WirePath",
    ], StringComparer.OrdinalIgnoreCase);

    /// <summary>The procedural model classes, case ignored.</summary>
    public static IReadOnlySet<string> ProceduralModelClasses => ProceduralModels;

    /// <summary>Whether a name, or its part before ':', names a procedural model class.</summary>
    public static bool IsProceduralModelClass(string name)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        return ProceduralModels.Contains(colon < 0 ? name : name[..colon]);
    }

    public static string Prefix(ResourceClass resourceClass) => Prefixes[(int)resourceClass];

    /// <summary>The class of a full name (GameWorld.dll 10094C10); a malformed name or an unknown prefix throws.</summary>
    public static ResourceClass ClassOf(string name)
    {
        if (name.Length < 4 || name[3] != ':')
        {
            throw new ArgumentException($"Invalid resource name '{name}'.", nameof(name));
        }

        for (var i = 0; i < Prefixes.Length; i++)
        {
            if (name.AsSpan(0, 3).Equals(Prefixes[i], StringComparison.OrdinalIgnoreCase))
            {
                return (ResourceClass)i;
            }
        }

        throw new ArgumentException($"Resource class not identified: '{name}'.", nameof(name));
    }

    /// <summary>The name after the prefix and ':'.</summary>
    public static string Rest(string name) => name.Length > 4 ? name[4..] : "";

    /// <summary>
    /// The resource a MODEL value names (CMapData slot 29, GameWorld.dll 1009BD90): a name with
    /// <c>.XW</c> is a BSP model, a name whose part before ':' is a procedural model class is CTM,
    /// anything else an .xmd under Sbz1\Models.
    /// </summary>
    public static string Model(string name)
    {
        if (name.Contains(".XW", StringComparison.OrdinalIgnoreCase))
        {
            return "BSP:" + name;
        }

        return IsProceduralModelClass(name) ? "CTM:" + name : "XMD:" + name;
    }
}

/// <summary>
/// The resources of one world under local numbers, one table per world and side (CMapData,
/// analysis/engine/resources.md §Таблица карты CMapData). Number 0 is "no resource". The server
/// numbers names as its objects ask for them and sends every (number, class, name) to its clients,
/// which put each name under the same number: objects carry numbers, never names.
/// </summary>
public sealed class MapResources
{
    private readonly List<(ResourceClass Class, string Name)> _entries = [(ResourceClass.Dll, "")];
    private readonly Dictionary<string, int> _numbers = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="worldName">The world's path under Sbz1\Worlds, with or without .xw.</param>
    public MapResources(string worldName)
    {
        WorldName = worldName;
        WorldFile = Path.HasExtension(worldName) ? worldName : worldName + ".XW";
        ExpandFile = WorldFile;
    }

    public string WorldName { get; }

    /// <summary>The world's file under Sbz1\Worlds.</summary>
    public string WorldFile { get; }

    /// <summary>
    /// What <c>$WORLD</c> stands for: the world's file, or a prefab's file while the prefab's
    /// objects are made.
    /// </summary>
    public string ExpandFile { get; set; }

    /// <summary>Numbers in use, 0 included.</summary>
    public int Count => _entries.Count;

    public ResourceClass ClassOf(int number) => _entries[number].Class;

    /// <summary>The full name under a number; "" for 0 or a number not set.</summary>
    public string NameOf(int number) => number > 0 && number < _entries.Count ? _entries[number].Name : "";

    /// <summary>The number of a full name, or 0.</summary>
    public int Find(string name) => _numbers.GetValueOrDefault(Expand(name));

    /// <summary>The number of a full name, adding it at the end if it is new (the server's side).</summary>
    public int GetOrAdd(string name)
    {
        name = Expand(name);
        if (_numbers.TryGetValue(name, out var number))
        {
            return number;
        }

        var resourceClass = ResourceNames.ClassOf(name);
        number = _entries.Count;
        _entries.Add((resourceClass, name));
        _numbers[name] = number;
        return number;
    }

    /// <summary>Puts a name under the number the server gave it (the client's side, GameWorld.dll 100CB620).</summary>
    public void Set(int number, ResourceClass resourceClass, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        while (_entries.Count <= number)
        {
            _entries.Add((ResourceClass.Dll, ""));
        }

        if (_entries[number].Name.Length > 0)
        {
            _numbers.Remove(_entries[number].Name);
        }

        _entries[number] = (resourceClass, name);
        _numbers[name] = number;
    }

    /// <summary>A model by its MODEL value (<see cref="ResourceNames.Model"/>).</summary>
    public int Model(string name) => GetOrAdd(ResourceNames.Model(name));

    /// <summary>Submodel <paramref name="index"/> of the world's BSP (<c>$WORLD:n</c>, BSPMODELINDEX).</summary>
    public int WorldModel(int index) => GetOrAdd(string.Create(CultureInfo.InvariantCulture, $"BSP:{ExpandFile}:{index}"));

    /// <summary>The object class resource <c>CLS:name</c>.</summary>
    public int Class(string className) => GetOrAdd("CLS:" + className);

    /// <summary>
    /// <c>$WORLD[:n]</c> after the prefix becomes the world's file and submodel, n = 0 by default
    /// (GameWorld.dll 1009BF40 and neighbours).
    /// </summary>
    public string Expand(string name)
    {
        if (name.Length < 10 || !name.AsSpan(4).StartsWith("$WORLD", StringComparison.OrdinalIgnoreCase))
        {
            return name;
        }

        var rest = name[10..];
        var index = rest.StartsWith(':') ? rest[1..] : "0";
        return string.Create(CultureInfo.InvariantCulture, $"{name[..4]}{ExpandFile}:{index}");
    }
}
