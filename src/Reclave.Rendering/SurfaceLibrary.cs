using Reclave.Engine;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Registry;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>The materials procedural models draw with: surfaces by name, textures with a raster mode.</summary>
public interface IProceduralMaterials
{
    /// <summary>A surface of CompiledSurfaces.xsu by name, or null when the installation has none.</summary>
    SurfaceMaterial? Surface(string name);

    /// <summary>A texture drawn in a raster mode (<see cref="SurfaceMaterial.FromTexture"/>), or null when there is no such texture.</summary>
    SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false);

    /// <summary>Loads a texture before the first frame (slot 17 of CXR_Model_Custom).</summary>
    void PrecacheTexture(string name);
}

/// <summary>
/// The installation's surfaces (Sbz1\surfaces\CompiledSurfaces.xsu) as materials, made once per name,
/// and materials of textures in a raster mode: what the HUD and procedural models draw with.
/// </summary>
public sealed class SurfaceLibrary : IProceduralMaterials
{
    private readonly TextureCache _textures;
    private readonly MaterialStateCache _states;
    private readonly Texture2D _white;
    private readonly SurfaceContainer _surfaces;
    private readonly SceneSettings? _settings;
    private readonly Dictionary<string, SurfaceMaterial?> _materials = new(StringComparer.OrdinalIgnoreCase);

    // Per texture name, a slot for each raster mode with and without depth writes.
    private readonly Dictionary<string, SurfaceMaterial?[]> _textureMaterials = new(StringComparer.OrdinalIgnoreCase);

    public SurfaceLibrary(ResourceManager files, TextureCache textures, Texture2D white, MaterialStateCache states, SceneSettings? settings = null)
    {
        _textures = textures;
        _states = states;
        _white = white;
        _settings = settings;
        _surfaces = CreateSurfaces(files.FindFile("surfaces/CompiledSurfaces.xsu") is { } path
            ? SurfaceContainer.ReadCompiled(path) : []);
    }

    internal static SurfaceContainer CreateSurfaces(IEnumerable<Surface> compiled)
    {
        var surfaces = new SurfaceContainer();
        surfaces.Add([CreateDefaultSurface()]);
        surfaces.Add(compiled);
        return surfaces;
    }

    // MXR:100266D0: поверхность 0 создаётся до загрузки контейнеров.
    internal static Surface CreateDefaultSurface() => SurfaceText.Read(EntityText.Parse("""
        {
            "CLASSNAME" "SURFACE"
            "NAME" "$$$DEFAULT$$$"
            {
                "CLASSNAME" "TLAYER"
                "TEXTURE" "SPECIAL_DEFAULTSURF"
            }
        }
        """))[0];

    public SurfaceMaterial? Surface(string name)
    {
        if (!_materials.TryGetValue(name, out var material))
        {
            material = _surfaces.Find(name) is { } surface ? new SurfaceMaterial(surface, _textures, _white, _states, _settings) : null;
            _materials[name] = material;
        }

        return material;
    }

    public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false)
    {
        if (!_textureMaterials.TryGetValue(name, out var slots))
        {
            slots = new SurfaceMaterial?[2 * (1 + (int)RasterMode.DestAlphaBlend)];
            _textureMaterials[name] = slots;
        }

        var slot = (2 * (int)mode) + (depthWrite ? 1 : 0);
        if (slot >= slots.Length || _textures.Get(name) is null)
        {
            return null;
        }

        return slots[slot] ??= SurfaceMaterial.FromTexture(name, mode, depthWrite, _textures, _white, _states, _settings);
    }

    public void PrecacheTexture(string name) => _textures.Get(name);

    /// <summary>Материалы держат последние текстуры проходов; они не переживают смену карты.</summary>
    public void Clear() { _materials.Clear(); _textureMaterials.Clear(); }
}
