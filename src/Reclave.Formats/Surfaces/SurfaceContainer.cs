using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Surfaces;

/// <summary>
/// Surfaces by name, case-insensitive; the first surface of a name wins. Filled from
/// Sbz1\surfaces\CompiledSurfaces.xsu (a MOS DATAFILE2.0 with one SURFACES entry) and from
/// .xtx text files such as the sky surfaces.
/// </summary>
public sealed class SurfaceContainer
{
    private readonly Dictionary<string, Surface> _surfaces = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _surfaces.Count;

    public IEnumerable<Surface> Surfaces => _surfaces.Values;

    public Surface? Find(string name) => _surfaces.GetValueOrDefault(name);

    public void Add(IEnumerable<Surface> surfaces)
    {
        foreach (var surface in surfaces)
        {
            _surfaces.TryAdd(surface.Name, surface);
        }
    }

    /// <exception cref="InvalidDataException">The file has no SURFACES entry or a record is malformed.</exception>
    public static Surface[] ReadCompiled(string path)
    {
        using var file = DataFile.Open(path);
        var entry = file.Find("SURFACES") ?? throw new InvalidDataException($"{Path.GetFileName(path)} has no SURFACES entry.");
        return SurfaceBinary.ReadAll(file.ReadData(entry), entry.UserData0);
    }
}
