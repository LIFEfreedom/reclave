using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Images;
using Reclave.Formats.Tests;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV11 I11-5: textures of a container on a real device.</summary>
public sealed class TextureCacheTests
{
    [GraphicsFact]
    public void ATextureGoesUpWithItsMipsInItsOwnColours() => GraphicsHost.Run((device, _) =>
    {
        using var container = Container(0, 0, ("Wall", [Mip(2, 2, 10, 20, 30, 40), Mip(1, 1, 1, 2, 3, 4)]));
        using var cache = new TextureCache(device, container);

        var texture = cache.Get("wall")!;
        Assert.Equal((2, 2, 2), (texture.Width, texture.Height, texture.LevelCount));
        // The file keeps BGRA.
        Assert.All(Pixels(texture, 0, 4), pixel => Assert.Equal(new Color(30, 20, 10, 40), pixel));
        Assert.Equal(new Color(3, 2, 1, 4), Pixels(texture, 1, 1)[0]);
        Assert.Same(texture, cache.Get("WALL"));
        Assert.Null(cache.Get("Nothing"));
        Assert.Equal(1, cache.Loaded);
        Assert.True(cache.HasAlpha("Wall"));

        cache.Clear();
        Assert.True(texture.IsDisposed);
        Assert.Equal(0, cache.Loaded);
    });

    [GraphicsFact]
    public void PicmipReloadsOnlyItsClassFromALowerLevel() => GraphicsHost.Run((device, _) =>
    {
        using var container = Container(0, 3, ("Wall", [Mip(2, 2, 0, 0, 255, 255), Mip(1, 1, 255, 0, 0, 255)]));
        using var cache = new TextureCache(device, container);
        var full = cache.Get("Wall")!;

        cache.SetPicmip(2, 1);
        Assert.Same(full, cache.Get("Wall"));

        cache.SetPicmip(3, 1);
        Assert.True(full.IsDisposed);
        var half = cache.Get("Wall")!;
        Assert.Equal((1, 1), (half.Width, half.Height));
        Assert.Equal(new Color(0, 0, 255), Pixels(half, 0, 1)[0]);
        // Coordinates in texels still go by the size in the file.
        Assert.Equal(new Point(2, 2), cache.OriginalSize("Wall"));
        Assert.Throws<ArgumentOutOfRangeException>(() => cache.SetPicmip(16, 0));
    });

    [GraphicsFact]
    public void AnotherAnisotropyChangesTheFilterAndKeepsTheClamp() => GraphicsHost.Run((device, _) =>
    {
        // 4: the texture is clamped across, not down.
        using var container = Container(4, 0, ("Moon", [Mip(1, 1, 1, 1, 1, 255)]));
        using var cache = new TextureCache(device, container);
        var sampler = Assert.IsType<SamplerState>(cache.Get("Moon")!.Tag);
        Assert.Equal((TextureFilter.Linear, TextureAddressMode.Clamp, TextureAddressMode.Wrap), (sampler.Filter, sampler.AddressU, sampler.AddressV));

        cache.SetAnisotropy(8);
        var sharper = Assert.IsType<SamplerState>(cache.Get("Moon")!.Tag);
        Assert.NotSame(sampler, sharper);
        Assert.Equal((TextureFilter.Anisotropic, 8, TextureAddressMode.Clamp, TextureAddressMode.Wrap),
            (sharper.Filter, sharper.MaxAnisotropy, sharper.AddressU, sharper.AddressV));
    });

    [GraphicsFact]
    public void ACubeTakesTheSixTexturesFromItsNameOn() => GraphicsHost.Run((device, _) =>
    {
        (string, byte[][])[] faces = [.. Enumerable.Range(0, 6).Select(face => ($"Sky{face}", new[] { Mip(1, 1, 0, 0, (byte)(40 * face), 255) }))];
        using (var container = Container(0x100, 0, faces))
        using (var cache = new TextureCache(device, container))
        {
            var cube = cache.GetCube("Sky0")!;
            for (var face = 0; face < 6; face++)
            {
                var pixel = new Color[1];
                cube.GetData((CubeMapFace)face, pixel);
                Assert.Equal(new Color(40 * face, 0, 0), pixel[0]);
            }

            Assert.Same(cube, cache.GetCube("sky0"));
            Assert.Throws<InvalidDataException>(() => cache.GetCube("Sky1")); // Five are left from here.
        }

        faces[3] = ("Sky3", [Mip(2, 2, 0, 0, 0, 255)]);
        using (var container = Container(0x100, 0, faces))
        using (var cache = new TextureCache(device, container))
        { Assert.Throws<InvalidDataException>(() => cache.GetCube("Sky0")); }
    });

    [GraphicsFact]
    public void FramesOfAnAnimationFollowTheirFirstTexture() => GraphicsHost.Run((device, _) =>
    {
        using var container = Container(0, 0, ("Fire0", [Mip(1, 1, 0, 0, 255, 255)]), ("Fire1", [Mip(1, 1, 0, 255, 0, 255)]));
        using var cache = new TextureCache(device, container);
        Assert.Same(cache.Get("Fire0"), cache.GetRelative("Fire0", 0));
        Assert.Same(cache.Get("Fire1"), cache.GetRelative("Fire0", 1));
        Assert.Null(cache.GetRelative("Fire0", 2));
        Assert.Null(cache.GetRelative("Nothing", 0));
    });

    internal static byte[] Mip(int width, int height, byte b, byte g, byte r, byte a) =>
        XtcBuilder.Mip(ImageStorage.Raw, ImageFormat.Rgba32, width, height, [.. Enumerable.Repeat((byte[])[b, g, r, a], width * height).SelectMany(pixel => pixel)]);

    internal static TextureContainer Container(int flags, byte textureClass, params (string Name, byte[][] Mips)[] textures) =>
        TextureContainer.Read(DataFile.Read(new MemoryStream(XtcBuilder.BuildWithProperties(flags, textureClass, textures))));

    private static Color[] Pixels(Texture2D texture, int level, int count)
    {
        var pixels = new Color[count];
        texture.GetData(level, null, pixels, 0, count);
        return pixels;
    }
}
