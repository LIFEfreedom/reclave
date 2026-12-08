using Reclave.Formats.Images;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>Uploads textures of CompiledTextures.xtc on first use, with their mip chains.</summary>
public sealed class TextureCache(GraphicsDevice device, TextureContainer container) : IDisposable
{
    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TextureCube> _cubes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, SamplerState> _samplers = [];
    // RndrD3D810017C60: все 16 классов начинаются с picmip=0 до чтения конфигурации.
    private readonly int[] _picmip = new int[16];

    public int Loaded => _textures.Count(pair => pair.Value is not null) + _cubes.Count;

    public int Anisotropy { get; private set; }

    /// <summary>Исходный размер для координат в текселях, независимо от picmip.</summary>
    public Point? OriginalSize(string name) => container.Find(name) is { } info ? new Point(info.Width, info.Height) : null;

    /// <summary>Сбрасывает только изменившиеся уровни данного класса; следующий проход загрузит их заново.</summary>
    public void SetPicmip(int textureClass, int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(textureClass);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(textureClass, _picmip.Length);
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        var previous = _picmip[textureClass];
        if (previous == level) { return; }
        _picmip[textureClass] = level;
        foreach (var (name, cube) in _cubes.ToArray())
        {
            var info = container.Find(name)!;
            if (info.TextureClass != textureClass || info.FirstMip(previous) == info.FirstMip(level)) continue;
            _cubes.Remove(name);
            cube.Dispose();
        }
        foreach (var (name, texture) in _textures.ToArray())
        {
            if (texture is null || container.Find(name) is not { } info || info.TextureClass != textureClass
                || info.FirstMip(previous) == info.FirstMip(level)) { continue; }
            _textures.Remove(name);
            texture.Dispose();
        }
    }

    /// <summary>Меняет фильтр уже загруженных текстур, сохраняя индивидуальную адресацию.</summary>
    public void SetAnisotropy(int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        if (Anisotropy == level) { return; }
        Anisotropy = level;
        foreach (var (address, previous) in _samplers.ToArray())
        {
            var replacement = CreateSampler(address);
            foreach (var texture in _textures.Values)
            { if (ReferenceEquals(texture?.Tag, previous)) { texture!.Tag = replacement; } }
            _samplers[address] = replacement;
            previous.Dispose();
        }
    }

    private SamplerState CreateSampler(int address) => new()
    {
        // RndrD3D8: R_ANISOTROPY=0 переводит анизотропный фильтр в линейный.
        Filter = Anisotropy == 0 ? TextureFilter.Linear : TextureFilter.Anisotropic,
        MaxAnisotropy = Math.Max(1, Anisotropy),
        AddressU = (address & 1) != 0 ? TextureAddressMode.Clamp : TextureAddressMode.Wrap,
        AddressV = (address & 2) != 0 ? TextureAddressMode.Clamp : TextureAddressMode.Wrap,
    };

    /// <summary>Whether the texture's format carries an alpha channel (Rgba32 or Alpha8).</summary>
    public bool HasAlpha(string name) =>
        container.Find(name)?.Format is ImageFormat.Rgba32 or ImageFormat.Alpha8;

    /// <summary>What the engine shows for a missing texture (SPECIAL_DEFAULT).</summary>
    public Texture2D? Default => Get("SPECIAL_DEFAULT");

    public bool IsCubeMap(string name) => container.Find(name)?.IsCubeMap == true;

    /// <summary>Порядок D3D8: +X, −X, +Y, −Y, +Z, −Z; не определяется суффиксом имени.</summary>
    public TextureCube? GetCube(string name)
    {
        if (_cubes.TryGetValue(name, out var cached)) return cached;
        if (container.Find(name) is not { IsCubeMap: true } info) return null;
        if (info.Index + 6 > container.Textures.Count) throw new InvalidDataException($"Неполная кубическая текстура '{name}'.");
        for (var face = 0; face < 6; face++)
        {
            var other = container.Textures[info.Index + face];
            if (other.Width != info.Width || other.Height != info.Height || other.Width != other.Height
                || other.MipCount != info.MipCount || other.Format != info.Format)
                throw new InvalidDataException($"Несовместимая грань {face} кубической текстуры '{name}'.");
        }
        var firstLevel = info.FirstMip(_picmip[info.TextureClass]);
        var size = container.ReadMip(info, firstLevel).Width;
        var fullChain = !info.NoMipmaps && info.MipCount - firstLevel == 1 + (int)Math.Log2(size);
        var cube = new TextureCube(device, size, fullChain, SurfaceFormat.Color);
        try
        {
            for (var face = 0; face < 6; face++)
            for (var level = 0; level < (fullChain ? info.MipCount - firstLevel : 1); level++)
            {
                var rgba = DecodeMip(container.ReadMip(container.Textures[info.Index + face], firstLevel + level));
                cube.SetData((CubeMapFace)face, level, null, rgba, 0, rgba.Length);
            }
            _cubes.Add(name, cube);
            return cube;
        }
        catch { cube.Dispose(); throw; }
        finally { TextureBindings.Invalidate(device); }
    }

    /// <summary>
    /// The texture <paramref name="offset"/> places after <paramref name="name"/> in the container:
    /// textureanim frames are consecutive texture ids (MXR.dll 10029150).
    /// </summary>
    public Texture2D? GetRelative(string name, int offset)
    {
        var info = container.Find(name);
        if (info is null || offset == 0)
        {
            return info is null ? null : Get(name);
        }

        var index = info.Index + offset;
        return index < container.Textures.Count ? Get(container.Textures[index].Name) : null;
    }

    /// <summary>The texture, or null when the container has no texture of this name.</summary>
    public Texture2D? Get(string name)
    {
        if (!_textures.TryGetValue(name, out var texture))
        {
            var info = container.Find(name);
            texture = info is null ? null : Load(info);
            if (texture is not null && info is not null)
            {
                var address = (info.ClampU ? 1 : 0) | (info.ClampV ? 2 : 0);
                if (!_samplers.TryGetValue(address, out var sampler))
                {
                    sampler = CreateSampler(address);
                    _samplers[address] = sampler;
                }
                // Адресация принадлежит загруженной текстуре, включая кадры TextureAnim.
                texture.Tag = sampler;
            }
            _textures[name] = texture;
        }

        return texture;
    }

    /// <summary>Освобождает текстуры карты, сохраняя параметры качества и общие sampler-состояния.</summary>
    public void Clear()
    {
        foreach (var texture in _textures.Values)
        {
            texture?.Dispose();
        }

        _textures.Clear();
        foreach (var cube in _cubes.Values) cube.Dispose();
        _cubes.Clear();
    }

    public void Dispose()
    {
        Clear();
        foreach (var sampler in _samplers.Values) { sampler.Dispose(); }
        _samplers.Clear();
    }

    private Texture2D Load(TextureInfo info)
    {
        var firstLevel = info.FirstMip(_picmip[info.TextureClass]);
        var first = container.ReadMip(info, firstLevel);
        var count = info.MipCount - firstLevel;
        // MonoGame требует полную цепочку до 1x1; nomipmap запрещает фильтрацию между уровнями.
        var fullChain = !info.NoMipmaps && count == 1 + (int)Math.Log2(Math.Max(first.Width, first.Height));
        var texture = new Texture2D(device, first.Width, first.Height, fullChain, SurfaceFormat.Color);
        try
        {
            for (var level = 0; level < (fullChain ? count : 1); level++)
            {
                UploadMip(texture, level, level == 0 ? first : container.ReadMip(info, firstLevel + level));
            }
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
        finally { TextureBindings.Invalidate(device); }
    }

    private void UploadMip(Texture2D texture, int level, ImageMip mip)
    {
        var rgba = DecodeMip(mip);
        texture.SetData(level, null, rgba, 0, rgba.Length);
    }

    private byte[] DecodeMip(ImageMip mip)
    {
        if (mip.Storage != ImageStorage.Jpeg)
        {
            return ImageDecoder.ToRgba(mip);
        }
        using var colour = DecodeJpeg(mip.Data);
        var pixels = new Color[colour.Width * colour.Height];
        colour.GetData(pixels);
        if (mip.AlphaJpeg is { } alphaStream)
        {
            using var alpha = DecodeJpeg(alphaStream);
            if (alpha.Width != colour.Width || alpha.Height != colour.Height)
            { throw new InvalidDataException("Размер JPEG альфы не совпадает с цветом."); }
            var alphaPixels = new Color[pixels.Length];
            alpha.GetData(alphaPixels);
            for (var i = 0; i < pixels.Length; i++) { pixels[i].A = alphaPixels[i].R; }
        }
        var rgba = new byte[pixels.Length * 4];
        for (var i = 0; i < pixels.Length; i++)
        {
            rgba[i * 4] = pixels[i].R; rgba[i * 4 + 1] = pixels[i].G;
            rgba[i * 4 + 2] = pixels[i].B; rgba[i * 4 + 3] = pixels[i].A;
        }
        return rgba;
    }

    private Texture2D DecodeJpeg(byte[] data)
    {
        using var stream = new MemoryStream(data);
        return Texture2D.FromStream(device, stream);
    }
}
