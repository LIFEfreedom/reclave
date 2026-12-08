using System.Buffers.Binary;
using System.Text;
using Reclave.Formats.Registry;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class CampaignSaveTests
{
    [Fact]
    public void ReadsOriginalCrcAndRejectsCorruption()
    {
        var text = Encoding.Latin1.GetBytes("*GAMESTATE\r\n{\r\n*GOLD 75\r\n}\r\n");
        // Отдельный эталонный регистр сдвига, а не вызов CRC из реализации.
        uint crc = 0;
        foreach (var value in text)
        {
            var bits = value;
            for (var bit = 0; bit < 8; bit++)
            {
                var feedback = (crc ^ bits) & 1;
                crc >>= 1;
                if (feedback != 0) { crc ^= 0xA001; }
                bits >>= 1;
            }
        }
        var file = new byte[text.Length + 4];
        for (var i = 0; i < text.Length; i++) { file[i] = (byte)(text[i] ^ 42); }
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(text.Length), crc);
        Assert.Equal("75", CampaignSave.Decode(file).GetValue("GOLD"));
        file[5] ^= 1;
        Assert.Throws<InvalidDataException>(() => CampaignSave.Decode(file));
    }

    [Fact]
    public void RoundTripPreservesRepeatedKeysEscapesAndUnknownState()
    {
        var state = new RegistryNode("GAMESTATE", "");
        state.Add(new RegistryNode("quoted key", "a\\b\"c\r\nd"));
        state.Add(new RegistryNode("REPEATED", "first"));
        state.Add(new RegistryNode("REPEATED", "second"));
        var campaign = new RegistryNode("CAMPAIGN", "Light");
        campaign.Add(new RegistryNode("L_M1", "3,50,50"));
        state.Add(campaign);
        var actual = CampaignSave.Decode(CampaignSave.Encode(state));
        Assert.Equal("a\\b\"c\r\nd", actual.GetValue("quoted key"));
        Assert.Equal(["first", "second"], actual.FindAll("REPEATED").Select(node => node.Value));
        Assert.Equal("3,50,50", actual.Find("CAMPAIGN")!.GetValue("L_M1"));
        Assert.Equal("Light", actual.Find("CAMPAIGN")!.Value);
    }

    [Fact]
    public void InvalidStateDoesNotReplaceAnExistingSave()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Reclave-save-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "gamestate.xrg");
        try
        {
            var state = new RegistryNode("GAMESTATE", ""); state.SetValue("GOLD", "75");
            CampaignSave.Save(path, state);
            var before = File.ReadAllBytes(path);
            state.SetValue("GOLD", "\uD800");
            Assert.Throws<EncoderFallbackException>(() => CampaignSave.Save(path, state));
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(directory));
        }
        finally { if (Directory.Exists(directory)) { Directory.Delete(directory, recursive: true); } }
    }

    [Fact]
    public void RejectsExcessiveNestingAndMissingRoot()
    {
        var text = string.Concat(Enumerable.Repeat("*x {\n", 66)) + new string('}', 66);
        Assert.Throws<InvalidDataException>(() => RegistryText.Parse(text));
        Assert.Throws<InvalidDataException>(() => CampaignSave.Decode(CampaignSave.Encode(new RegistryNode("OTHER", ""))));
        Assert.Throws<InvalidDataException>(() => CampaignSave.Decode([1, 2, 3]));
    }
}
