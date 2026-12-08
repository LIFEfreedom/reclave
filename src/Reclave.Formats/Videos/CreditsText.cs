using System.Collections.Immutable;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace Reclave.Formats.Videos;

/// <summary>Имена из таблицы PC-титров оригинального GameWorld.dll; DLL не исполняется.</summary>
public static class CreditsText
{
    // GW10051B20: 98 строк CStr, в порядке исходного массива. Здесь только RVA, без текста игры.
    private static readonly ImmutableArray<int> Addresses =
    [
        0x17BA5C, 0x1ACE00, 0x17BA7C, 0x17BA8C, 0x1ACE01, 0x17BAA0, 0x17BAB4,
        0x1ACE02, 0x17BAC8, 0x17BAD4, 0x1ACE03, 0x17BAE4, 0x17BAFC, 0x17BB10,
        0x17BB24, 0x1ACE04, 0x17BB38, 0x17BB50, 0x17BB68, 0x17BB7C, 0x1ACE05,
        0x17BB90, 0x17BBA0, 0x1ACE06, 0x17BBB4, 0x17BBC4, 0x17BBD8, 0x17BBEC,
        0x1ACE07, 0x17BC04, 0x17BC08, 0x17BC1C, 0x1ACE08, 0x17BC34, 0x17BC44,
        0x1ACE09, 0x1ACE0A, 0x1ACE0B, 0x17BC58, 0x1ACE0C, 0x17BC7C, 0x17BC8C,
        0x17BCA0, 0x1ACE0D, 0x17BCB4, 0x17BCCC, 0x1ACE0E, 0x17BCE0, 0x17BCF0,
        0x1ACE0F, 0x17BD04, 0x17BD18, 0x1ACE10, 0x17BD30, 0x17BD44, 0x1ACE11,
        0x17BD5C, 0x17BD78, 0x17BD8C, 0x1ACE12, 0x17BD9C, 0x17BDB0, 0x1ACE13,
        0x17BDC4, 0x17BDD8, 0x17BDF0, 0x17BE04, 0x1ACE14, 0x17BE1C, 0x17BE2C,
        0x17BE40, 0x17BE54, 0x17BE64, 0x17BE78, 0x17BE8C, 0x1ACE15, 0x17BEA4,
        0x17BEB8, 0x17BED0, 0x1ACE16, 0x17BEE0, 0x17BF04, 0x17BF20, 0x17BF34,
        0x1ACE17, 0x17BF4C, 0x17BF6C, 0x17BF80, 0x17BF94, 0x17BFA8, 0x1ACE18,
        0x17BFC0, 0x17BFD0, 0x17BFE4, 0x17BFF8, 0x17C00C, 0x17C020, 0x17C034,
    ];

    public static IReadOnlyList<string> Load(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 16 * 1024 * 1024 || Convert.ToHexString(SHA256.HashData(stream)) !=
            "2E63E20FBC1EFF5CA0AE45EA25C3D530BCD9C7C0FB39328FD8AFC44A43E20596")
        { throw new InvalidDataException("Таблица титров этой версии GameWorld.dll пока не поддерживается."); }
        stream.Position = 0;
        using var pe = new PEReader(stream);
        return Addresses.Select(rva =>
        {
            // Пустые CStr ссылаются на нулевой виртуальный хвост .data, которого нет в файле PE.
            if (rva is >= 0x1ACE00 and <= 0x1ACE18) { return ""; }
            var block = pe.GetSectionData(rva);
            var span = block.GetContent(0, Math.Min(512, block.Length)).AsSpan();
            var end = span.IndexOf((byte)0);
            if (end < 0) { throw new InvalidDataException("Незавершённая строка титров."); }
            return Encoding.Latin1.GetString(span[..end]);
        }).ToArray();
    }
}
