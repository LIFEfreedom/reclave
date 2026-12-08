using System.Buffers.Binary;
using System.Text;

namespace Reclave.Formats.Registry;

/// <summary>Прогресс кампании: реестр, XOR 0x2A и CRC открытого текста (GW:100ED0F0).</summary>
public static class CampaignSave
{
    private const int MaxBytes = 4 * 1024 * 1024;

    public static RegistryNode Load(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is < 4 or > MaxBytes) { throw new InvalidDataException("Неверный размер сохранения."); }
        var file = new byte[(int)stream.Length];
        stream.ReadExactly(file);
        return Decode(file);
    }

    public static RegistryNode Decode(ReadOnlySpan<byte> file)
    {
        if (file.Length is < 4 or > MaxBytes) { throw new InvalidDataException("Неверный размер сохранения."); }
        var text = file[..^4].ToArray();
        for (var i = 0; i < text.Length; i++) { text[i] ^= 0x2A; }
        if (Crc(text) != BinaryPrimitives.ReadUInt32LittleEndian(file[^4..]))
        { throw new InvalidDataException("CRC сохранения не совпадает."); }
        return RegistryText.Parse(RegistryText.Decode(text)).Find("GAMESTATE")
            ?? throw new InvalidDataException("В сохранении нет GAMESTATE.");
    }

    public static byte[] Encode(RegistryNode state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var text = new StringBuilder();
        Write(text, state, 0);
        // Оригинальные реестры используют однобайтовые строки; неизвестный символ нельзя терять.
        var encoding = Encoding.GetEncoding(28591, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        var body = encoding.GetBytes(text.ToString());
        if (body.Length > MaxBytes - 4) { throw new InvalidDataException("Сохранение слишком велико."); }
        var file = new byte[body.Length + 4];
        for (var i = 0; i < body.Length; i++) { file[i] = (byte)(body[i] ^ 0x2A); }
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(body.Length), Crc(body));
        return file;
    }

    /// <summary>Сначала полный временный файл, затем замена: не оставлять обрезанный прогресс.</summary>
    public static void Save(string path, RegistryNode state)
    {
        var file = Encode(state);
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, file);
            File.Move(temporary, full, overwrite: true);
        }
        finally { if (File.Exists(temporary)) { File.Delete(temporary); } }
    }

    public static uint Crc(ReadOnlySpan<byte> text)
    {
        uint crc = 0;
        foreach (var value in text)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                if ((((uint)value >> bit) ^ crc) % 2 != 0) { crc ^= 0x14002; }
                crc >>= 1;
            }
        }
        return crc;
    }

    private static void Write(StringBuilder text, RegistryNode node, int depth)
    {
        if (depth > 64) { throw new InvalidDataException("Реестр сохранения слишком глубокий."); }
        text.Append(' ', depth).Append('"').Append(Escape(node.Key)).Append("\" \"")
            .Append(Escape(node.Value)).Append("\"\r\n");
        if (node.Children.Count == 0) { return; }
        text.Append(' ', depth).Append("{\r\n");
        foreach (var child in node.Children) { Write(text, child, depth + 1); }
        text.Append(' ', depth).Append("}\r\n");
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal);
}
