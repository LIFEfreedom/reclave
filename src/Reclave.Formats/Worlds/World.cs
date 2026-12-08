using System.Buffers.Binary;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Navigation;
using Reclave.Formats.Registry;

namespace Reclave.Formats.Worlds;

/// <summary>
/// An .xw world: BSP models (model 0 is the level itself), the objects placed in it and its
/// resource records (the baked paths are record 0).
/// </summary>
public sealed class World
{
    private PathLibrary?[]? _paths;
    private bool[]? _notPaths;

    private World(BspModel[] models, RegistryNode[] objects, byte[][] resources)
    {
        Models = models;
        Objects = objects;
        Resources = resources;
    }

    public IReadOnlyList<BspModel> Models { get; }

    /// <summary>OBJECTATTRIBS: one registry tree per object (CLASSNAME, ORIGIN, BSPMODELINDEX, ...).</summary>
    public IReadOnlyList<RegistryNode> Objects { get; }

    /// <summary>RESOURCES/RESOURCE records as bytes, by number (resources XWD:file.xw:k).</summary>
    public IReadOnlyList<byte[]> Resources { get; }

    /// <summary>Версия сетки: 0 — отсутствует, 0x100 — старые данные без рабочего читателя.</summary>
    public ushort NavigationGridVersion { get; private init; }
    public NavigationGrid? NavigationGrid { get; private init; }
    public NavigationGraph? NavigationGraph { get; private init; }

    /// <summary>Record <paramref name="record"/> read as paths, or null when there is none or it is not a path record.</summary>
    public PathLibrary? Paths(int record = 0)
    {
        if (record < 0 || record >= Resources.Count)
        {
            return null;
        }

        _paths ??= new PathLibrary?[Resources.Count];
        _notPaths ??= new bool[Resources.Count];
        if (_paths[record] is null && !_notPaths[record])
        {
            var bytes = Resources[record];
            if (bytes.Length < 4 || BinaryPrimitives.ReadInt32LittleEndian(bytes) != PathLibrary.Version)
            {
                // Not a path record by its header: no parse, no exception.
                _notPaths[record] = true;
                return null;
            }

            try
            {
                _paths[record] = PathLibrary.Read(bytes);
            }
            catch (InvalidDataException)
            {
                _notPaths[record] = true;
                return null;
            }
        }

        return _paths[record];
    }

    public static World Open(string path)
    {
        using var file = DataFile.Open(path);
        return Read(file);
    }

    /// <exception cref="InvalidDataException">The world is malformed.</exception>
    public static World Read(DataFile file)
    {
        var models = file.Find("BSPMODELS")?.FindAll("BSPMODEL").Select(directory => BspModel.Read(file, directory)).ToArray() ?? [];
        var attributes = file.Find("OBJECTATTRIBS");
        var objects = attributes is null ? [] : RegistryBinary.ReadTrees(file.ReadData(attributes), attributes.UserData0);
        var resources = file.Find("RESOURCES")?.FindAll("RESOURCE").Select(file.ReadData).ToArray() ?? [];
        var grid = file.Find("NAVIGATIONGRID");
        var version = grid is null ? (ushort)0 : Navigation.NavigationGrid.Version(file, grid);
        if (version is not (0 or 0x100 or 0x200))
        {
            throw new InvalidDataException($"Неподдерживаемая версия навигации: 0x{version:X}.");
        }
        return new World(models, objects, resources)
        {
            NavigationGridVersion = version,
            NavigationGrid = version == 0x200 ? Navigation.NavigationGrid.Read(file, grid!) : null,
            NavigationGraph = file.Find("NAVIGATIONGRAPH") is { } graph ? Navigation.NavigationGraph.Read(file, graph) : null,
        };
    }
}
