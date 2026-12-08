using System.Buffers.Binary;
using System.Text;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Images;

/// <summary>One texture of an .xtc container, as described by its IMAGEDIRECTORY5 entry.</summary>
public sealed class TextureInfo
{
    internal TextureInfo(int index, string name, int width, int height, int mipCount, ImageStorage storage, ImageFormat format, int recordOffset, byte[] properties)
    {
        Index = index;
        Name = name;
        Width = width;
        Height = height;
        MipCount = mipCount;
        Storage = storage;
        Format = format;
        RecordOffset = recordOffset;
        Properties = properties;
    }

    /// <summary>Position in the directory; names are not unique (36 duplicates in the Steam build).</summary>
    public int Index { get; }

    public string Name { get; }

    public int Width { get; }

    public int Height { get; }

    public int MipCount { get; }

    public ImageStorage Storage { get; }

    public ImageFormat Format { get; }

    /// <summary>File offset of the texture record: int32 mip offsets, then the mips.</summary>
    public int RecordOffset { get; }

    /// <summary>CTC_TextureProperties 0x102: версия uint16, флаги uint32, затем параметры фильтров.</summary>
    public IReadOnlyList<byte> Properties { get; }

    /// <summary>Ограничение U/V краями текстуры (MSystem: ms_TxtPropFlagsTranslate, биты 2/3).</summary>
    public bool ClampU => (Properties[2] & 4) != 0;
    public bool ClampV => (Properties[2] & 8) != 0;

    /// <summary>MSystem1005D450: класс picmip находится в байте 9 свойств после версии.</summary>
    public int TextureClass => Math.Min(Properties[11], (byte)15);
    public bool NoPicmip => (Properties[2] & 2) != 0;
    public bool NoMipmaps => (Properties[2] & 1) != 0;

    /// <summary>MSystem: флаг 0x100 отмечает первую из шести последовательных граней куба.</summary>
    public bool IsCubeMap => (Properties[3] & 1) != 0;

    /// <summary>RndrD3D81001EF70: nopicmip и число доступных уровней ограничивают picmip.</summary>
    public int FirstMip(int picmip)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(picmip);
        return NoPicmip ? 0 : Math.Min(picmip, MipCount - 1);
    }

    public override string ToString() => Name;
}

/// <summary>
/// Texture container (.xtc, CTextureContainer_VirtualXTC in MSystem.dll): an IMAGEDIRECTORY5 entry
/// describing every texture and one TEXTURES block with the records. Layout: analysis/formats/xtc.md.
/// </summary>
public sealed class TextureContainer : IDisposable
{
    private const int DirectoryTail = 54;

    private readonly DataFile _file;
    private readonly DataFileEntry _textures;
    private readonly Dictionary<string, TextureInfo> _byName;

    private TextureContainer(DataFile file, DataFileEntry textures, TextureInfo[] list)
    {
        _file = file;
        _textures = textures;
        Textures = list;
        _byName = new Dictionary<string, TextureInfo>(list.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var texture in list)
        {
            _byName.TryAdd(texture.Name, texture);
        }
    }

    public IReadOnlyList<TextureInfo> Textures { get; }

    public static TextureContainer Open(string path) => Read(DataFile.Open(path));

    /// <summary>Takes ownership of <paramref name="file"/>.</summary>
    /// <exception cref="InvalidDataException">The container or its directory is malformed.</exception>
    public static TextureContainer Read(DataFile file)
    {
        try
        {
            var directory = file.Find("IMAGEDIRECTORY5") ?? throw new InvalidDataException("No IMAGEDIRECTORY5 entry.");
            var textures = file.Find("TEXTURES") ?? throw new InvalidDataException("No TEXTURES entry.");
            var list = ParseDirectory(file.ReadData(directory), directory.UserData0, textures);
            return new TextureContainer(file, textures, list);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>First texture with this name, ignoring case.</summary>
    public TextureInfo? Find(string name) => _byName.GetValueOrDefault(name);

    /// <exception cref="InvalidDataException">The record or the mip is malformed.</exception>
    public ImageMip ReadMip(TextureInfo texture, int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(level, texture.MipCount);
        Span<byte> word = stackalloc byte[4];
        ReadAbsolute(texture.RecordOffset + (4 * level), word);
        var mipOffset = BinaryPrimitives.ReadInt32LittleEndian(word);
        var header = new byte[ImageMip.HeaderSize];
        ReadAbsolute(mipOffset, header);
        var payload = ImageMip.ReadPayloadSize(header);
        if (payload < 0 || (long)mipOffset + ImageMip.HeaderSize + payload > (long)_textures.DataOffset + _textures.DataSize)
        {
            throw new InvalidDataException($"Mip {level} of '{texture.Name}' lies outside the TEXTURES block.");
        }

        var mip = new byte[ImageMip.HeaderSize + payload];
        ReadAbsolute(mipOffset, mip);
        return ImageMip.Parse(mip);
    }

    public void Dispose() => _file.Dispose();

    private void ReadAbsolute(long fileOffset, Span<byte> destination)
    {
        var relative = fileOffset - _textures.DataOffset;
        if (relative < 0 || relative > int.MaxValue)
        {
            throw new InvalidDataException($"Offset 0x{fileOffset:X} lies outside the TEXTURES block.");
        }

        try
        {
            _file.ReadData(_textures, (int)relative, destination);
        }
        catch (ArgumentOutOfRangeException e)
        {
            throw new InvalidDataException($"Offset 0x{fileOffset:X} lies outside the TEXTURES block.", e);
        }
    }

    // Entry: int32 -1, int32 0, name (int32 length + chars padded to 4), int32 0, int32 mips,
    // int32 0x200, int32 storage, int32 mip-0 payload size, int32 width, int32 height,
    // int32 format, int32 record offset, 18 bytes of properties.
    private static TextureInfo[] ParseDirectory(ReadOnlySpan<byte> data, int count, DataFileEntry textures)
    {
        // An entry is its 12-byte head, an empty name, and the 54-byte tail.
        Counts.CheckCount(count, 12 + DirectoryTail, data.Length, "Texture directory entries");

        var list = new TextureInfo[count];
        var position = 0;
        for (var i = 0; i < count; i++)
        {
            if (position + 12 > data.Length)
            {
                throw new InvalidDataException($"Directory entry {i} is truncated.");
            }

            var nameLength = Int32At(data, position + 8);
            if (nameLength < 0 || nameLength > data.Length)
            {
                throw new InvalidDataException($"Directory entry {i} has a bad name length.");
            }

            var padded = (nameLength + 3) & ~3;
            if ((long)position + 12 + padded + DirectoryTail > data.Length)
            {
                throw new InvalidDataException($"Directory entry {i} is truncated.");
            }

            var name = Encoding.Latin1.GetString(data.Slice(position + 12, nameLength));
            var fields = data.Slice(position + 12 + padded, 9 * 4);
            var mips = Int32At(fields, 4);
            var width = Int32At(fields, 20);
            var height = Int32At(fields, 24);
            var record = Int32At(fields, 32);
            if (mips <= 0 || width <= 0 || height <= 0 ||
                record < textures.DataOffset || (long)record + (4L * mips) > (long)textures.DataOffset + textures.DataSize)
            {
                throw new InvalidDataException($"Directory entry {i} ('{name}') is out of range.");
            }

            var properties = data.Slice(position + 12 + padded + (9 * 4), 18).ToArray();
            list[i] = new TextureInfo(i, name, width, height, mips, (ImageStorage)Int32At(fields, 12), (ImageFormat)Int32At(fields, 28), record, properties);
            position += 12 + padded + DirectoryTail;
        }

        if (position != data.Length)
        {
            throw new InvalidDataException($"IMAGEDIRECTORY5 has {data.Length - position} unparsed bytes.");
        }

        return list;
    }

    private static int Int32At(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
}
