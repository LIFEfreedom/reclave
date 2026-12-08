using Reclave.Formats.Worlds;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>
/// The world's lightmap pages as textures, built from LIGHTMAPS2 at the places LIGHTMAPINFO2 gives
/// (the same pages the engine stores in LIGHTMAPS3, but without their RGB565 quantization). Sampled
/// bilinearly without mipmaps, like the original.
/// </summary>
public sealed class LightmapPages : IDisposable
{
    private readonly List<Texture2D> _pages = [];

    public LightmapPages(GraphicsDevice device, BspLightmaps? lightmaps)
    {
        Lightmaps = lightmaps;
        for (var page = 0; page < (lightmaps?.Pages.Count ?? 0); page++)
        {
            var info = lightmaps!.Pages[page];
            var texture = new Texture2D(device, info.Width, info.Height, false, SurfaceFormat.Color);
            texture.SetData(lightmaps.BuildPage(page));
            _pages.Add(texture);
        }
        TextureBindings.Invalidate(device);
    }

    public BspLightmaps? Lightmaps { get; }

    public int Count => _pages.Count;

    public Texture2D this[int page] => _pages[page];

    public void Dispose()
    {
        foreach (var page in _pages)
        {
            page.Dispose();
        }

        _pages.Clear();
    }
}
