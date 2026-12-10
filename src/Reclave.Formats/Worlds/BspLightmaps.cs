using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Worlds;

/// <summary>One lightmap of LIGHTMAPS2: <see cref="Width"/> x <see cref="Height"/> luxels of 3 bytes (B, G, R), row by row.</summary>
public readonly record struct BspLightmap(int Width, int Height, int Offset);

/// <summary>
/// LIGHTMAPINFO2 of a lightmap: the luxel size in s,t units (<see cref="Scale"/>, 32 for most faces,
/// i.e. 8 world units at |U| = 0.25), the lightmap's place in page <see cref="Page"/>, and its size
/// halved and rounded down (bytes 4 and 5; only spline faces use them).
/// </summary>
public readonly record struct BspLightmapPlacement(int Scale, int X, int Y, int Page, int HalfWidth, int HalfHeight);

/// <summary>A page of the lightmap atlas (LIGHTMAPCLUSTERS2): its size and the lightmap runs it holds.</summary>
public sealed record BspLightmapPage(int Width, int Height, IReadOnlyList<(int First, int Count)> Elements);

/// <summary>
/// The lightmaps of a world, stored in model 0 and shared by every model of the world: LIGHTMAPS2
/// (the lightmaps), LIGHTMAPINFO2 (6 bytes each: luxel size, x/2, y/2, page, w/2, h/2) and
/// LIGHTMAPCLUSTERS2 (the pages). The engine builds its pages from LIGHTMAPS2 exactly as
/// <see cref="BuildPage"/> does (MXR.dll 100D7C00; the same pages are stored in LIGHTMAPS3, some
/// of them quantized to RGB565). Face UVs: <see cref="PageTexel"/>. See analysis/formats/bsp.md.
/// </summary>
public sealed class BspLightmaps
{
    public const int Version = 0x100;
    /// <summary>
    /// ReviewV5 #260 (F5-3): pages are an atlas of the LIGHTMAPS2 luxels, so all pages
    /// of a world together may not hold more texels than this multiple of the luxel count
    /// (ReviewV7 F7-3: the budget is max(this multiple, MaxSlackPageTexels) - eight
    /// install prefabs pass only on the slack, up to 27.2 texels per luxel).
    /// </summary>
    public const int MaxPageTexelsPerLuxel = 16;
    /// <summary>
    /// One full-size page of slack: a world with almost no luxels still decodes its pages
    /// (CountChecksTests pins a single empty page with no luxels at all).
    /// </summary>
    public const long MaxSlackPageTexels = 4096L * 4096;
    private const int HeaderSize = 16;
    private const int RecordSize = 6;

    private readonly byte[] _luxels;

    private BspLightmaps(int format, BspLightmap[] lightmaps, byte[] luxels, BspLightmapPlacement[] placements, BspLightmapPage[] pages)
    {
        Format = format;
        Lightmaps = lightmaps;
        _luxels = luxels;
        Placements = placements;
        Pages = pages;
    }

    /// <summary>The image format of LIGHTMAPS2 (0x20: 24-bit B, G, R).</summary>
    public int Format { get; }

    public IReadOnlyList<BspLightmap> Lightmaps { get; }

    /// <summary>LIGHTMAPINFO2, one per lightmap.</summary>
    public IReadOnlyList<BspLightmapPlacement> Placements { get; }

    public IReadOnlyList<BspLightmapPage> Pages { get; }

    /// <summary>The lightmap's luxels, 3 bytes each in B, G, R order.</summary>
    public ReadOnlySpan<byte> Luxels(BspLightmap lightmap) => _luxels.AsSpan(lightmap.Offset, lightmap.Width * lightmap.Height * 3);

    /// <summary>
    /// Texel position in the lightmap's page of the point with texture coordinates <paramref name="st"/>
    /// on a face whose smallest s and t are <paramref name="stMinimum"/> (MXR.dll 10068320): the
    /// minimum falls on the centre of the lightmap's first luxel. Divide by the page size for UVs.
    /// </summary>
    public Vector2 PageTexel(int lightmap, Vector2 st, Vector2 stMinimum)
    {
        var placement = Placements[lightmap];
        return new Vector2(placement.X, placement.Y) + new Vector2(0.5f) + ((st - stMinimum) / placement.Scale);
    }

    /// <summary>
    /// Texel position in the page for a spline face's lightmap at patch parameters (u, v) (MXR.dll
    /// 100AF5D0, 1004FC50): u = 0 hits the first luxel's centre and u = 1 the centre of luxel
    /// 2·(w/2) − 1, so a lightmap of odd width never shows its last column (the engine does it so).
    /// </summary>
    public Vector2 SplineTexel(int lightmap, Vector2 uv)
    {
        var placement = Placements[lightmap];
        return new Vector2(
            placement.X + 0.5f + (uv.X * ((2 * placement.HalfWidth) - 1)),
            placement.Y + 0.5f + (uv.Y * ((2 * placement.HalfHeight) - 1)));
    }

    /// <summary>
    /// The page as R, G, B, A bytes: each run's first lightmap copied to its place, later ones of the
    /// run added with saturation; unused texels black.
    /// </summary>
    public byte[] BuildPage(int page)
    {
        var info = Pages[page];
        var rgba = new byte[info.Width * info.Height * 4];
        for (var i = 3; i < rgba.Length; i += 4)
        {
            rgba[i] = 255;
        }

        foreach (var (first, count) in info.Elements)
        {
            var place = Placements[first];
            for (var layer = 0; layer < count; layer++)
            {
                var lightmap = Lightmaps[first + layer];
                var luxels = Luxels(lightmap);
                for (var y = 0; y < lightmap.Height && place.Y + y < info.Height; y++)
                {
                    for (var x = 0; x < lightmap.Width && place.X + x < info.Width; x++)
                    {
                        var from = ((y * lightmap.Width) + x) * 3;
                        var to = (((place.Y + y) * info.Width) + place.X + x) * 4;
                        for (var c = 0; c < 3; c++)
                        {
                            var value = luxels[from + 2 - c];
                            rgba[to + c] = layer == 0 ? value : (byte)Math.Min(255, rgba[to + c] + value);
                        }
                    }
                }
            }
        }

        return rgba;
    }

    /// <exception cref="InvalidDataException">An entry is missing or malformed.</exception>
    public static BspLightmaps Read(DataFile file, DataFileEntry model)
    {
        var entry = model.Find("LIGHTMAPS2") ?? throw new InvalidDataException("The model has no LIGHTMAPS2 entry.");
        var data = file.ReadData(entry);
        if (data.Length < HeaderSize || BinaryPrimitives.ReadInt32LittleEndian(data) != Version)
        {
            throw new InvalidDataException("Unsupported LIGHTMAPS2 header.");
        }

        var format = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        var count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
        var size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12));
        var dataStart = HeaderSize + ((long)count * RecordSize);
        if (count != entry.UserData0 || count < 0 || size < 0 || dataStart + size != data.Length)
        {
            throw new InvalidDataException("LIGHTMAPS2 sizes do not add up.");
        }

        var lightmaps = new BspLightmap[count];
        for (var i = 0; i < count; i++)
        {
            var record = data.AsSpan(HeaderSize + (i * RecordSize), RecordSize);
            var lightmap = new BspLightmap(record[0], record[1], BinaryPrimitives.ReadInt32LittleEndian(record[2..]));
            if (lightmap.Offset < 0 || (long)lightmap.Offset + (lightmap.Width * lightmap.Height * 3) > size)
            {
                throw new InvalidDataException($"Lightmap {i} lies outside LIGHTMAPS2.");
            }

            lightmaps[i] = lightmap;
        }

        var pages = ReadPages(file, model, lightmaps, size / 3);
        return new BspLightmaps(format, lightmaps, data[(int)dataStart..], ReadPlacements(file, model, count, pages.Length), pages);
    }

    private static BspLightmapPlacement[] ReadPlacements(DataFile file, DataFileEntry model, int count, int pages)
    {
        var entry = model.Find("LIGHTMAPINFO2") ?? throw new InvalidDataException("The model has LIGHTMAPS2 but no LIGHTMAPINFO2.");
        var data = file.ReadData(entry);
        if (entry.UserData0 != count || data.Length != count * RecordSize)
        {
            throw new InvalidDataException("LIGHTMAPINFO2 does not match LIGHTMAPS2.");
        }

        var placements = new BspLightmapPlacement[count];
        for (var i = 0; i < count; i++)
        {
            var record = data.AsSpan(i * RecordSize, RecordSize);
            placements[i] = new BspLightmapPlacement(record[0], record[1] * 2, record[2] * 2, record[3], record[4], record[5]);
            // ReviewV12 F12-1: the renderer takes the face's page and divides by the luxel size.
            if (placements[i].Page >= pages || placements[i].Scale == 0)
            {
                throw new InvalidDataException($"LIGHTMAPINFO2 places lightmap {i} on page {placements[i].Page} of {pages}, {placements[i].Scale} units a luxel.");
            }
        }

        return placements;
    }

    // Per page: uint16 0x200, uint16 0x200, uint32 width, uint32 height, uint32 n, n x (uint16 first, uint8 count).
    private static BspLightmapPage[] ReadPages(DataFile file, DataFileEntry model, BspLightmap[] lightmaps, int luxelCount)
    {
        var entry = model.Find("LIGHTMAPCLUSTERS2") ?? throw new InvalidDataException("The model has LIGHTMAPS2 but no LIGHTMAPCLUSTERS2.");
        var data = file.ReadData(entry).AsSpan();
        // A page is at least its 16-byte header with no elements.
        Counts.CheckCount(entry.UserData0, 16, data.Length, "LIGHTMAPCLUSTERS2 pages");
        var pages = new BspLightmapPage[entry.UserData0];
        // ReviewV5 #260 (F5-3): pages are an atlas of the luxels above - a world of huge
        // empty pages would ask the renderer for gigabytes of textures.
        var budget = Math.Max((long)luxelCount * MaxPageTexelsPerLuxel, MaxSlackPageTexels);
        var position = 0;
        for (var p = 0; p < pages.Length; p++)
        {
            if (position + 16 > data.Length || BinaryPrimitives.ReadUInt16LittleEndian(data[position..]) != 0x200 ||
                BinaryPrimitives.ReadUInt16LittleEndian(data[(position + 2)..]) != 0x200)
            {
                throw new InvalidDataException($"Unsupported LIGHTMAPCLUSTERS2 page {p}.");
            }

            var width = BinaryPrimitives.ReadInt32LittleEndian(data[(position + 4)..]);
            var height = BinaryPrimitives.ReadInt32LittleEndian(data[(position + 8)..]);
            var elementCount = BinaryPrimitives.ReadInt32LittleEndian(data[(position + 12)..]);
            position += 16;
            if (width is <= 0 or > 4096 || height is <= 0 or > 4096 || elementCount < 0 || position + ((long)elementCount * 3) > data.Length)
            {
                throw new InvalidDataException($"LIGHTMAPCLUSTERS2 page {p} is malformed.");
            }

            var elements = new (int, int)[elementCount];
            // ReviewV6 #278 (F6-2): BuildPage copies count x w x h texels per element;
            // that work is bounded by the page's own area, or a few bytes of crafted
            // data would keep a thread busy for hours (install maximum: 1 layer per
            // element, work at most 0.92 of the page area).
            long work = 0;
            for (var i = 0; i < elementCount; i++)
            {
                var first = BinaryPrimitives.ReadUInt16LittleEndian(data[position..]);
                var count = data[position + 2];
                position += 3;
                // A run of none would still take the place of its first lightmap (ReviewV12 F12-1).
                if (count == 0 || first + count > lightmaps.Length)
                {
                    throw new InvalidDataException($"LIGHTMAPCLUSTERS2 page {p} names lightmaps out of range.");
                }

                for (var layer = 0; layer < count; layer++)
                {
                    // ReviewV7 F7-4: a 0x0 lightmap still costs its layer walk in
                    // BuildPage, so it charges at least one texel - and the check
                    // runs here, not after the page, or millions of zero-area
                    // layers would be walked before anyone counts them.
                    work += Math.Max(1L, (long)lightmaps[first + layer].Width * lightmaps[first + layer].Height);
                    if (work > 4L * width * height)
                    {
                        throw new InvalidDataException($"LIGHTMAPCLUSTERS2 page {p} holds more lightmap layers than its area allows.");
                    }
                }

                elements[i] = (first, count);
            }

            budget -= (long)width * height;
            if (budget < 0)
            {
                throw new InvalidDataException($"LIGHTMAPCLUSTERS2 page {p} puts the world over the lightmap texel budget.");
            }

            pages[p] = new BspLightmapPage(width, height, elements);
        }

        if (position != data.Length)
        {
            throw new InvalidDataException("LIGHTMAPCLUSTERS2 has trailing bytes.");
        }

        return pages;
    }
}
