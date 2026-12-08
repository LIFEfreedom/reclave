using Reclave.Formats.Sounds;
using Xunit;

namespace Reclave.Formats.Tests;

/// <summary>Dialogues: items as lines and blocks, their defaults, and the merge with the parents.</summary>
public class DialogueTests
{
    [Fact]
    public void ADialogueLaysItsLinesOverItsParent()
    {
        var directory = Directory.CreateTempSubdirectory("reclave-dialogues");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "Default.xrg"), """
                *dialogue
                {
                	*1 // Reinforcement
                	{
                		*text "Reinforcement"
                		*subtitle_duration 4
                	}

                	*20 Sats_ground
                	*25
                	*31 fw_ground
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "Dlg_Knight.xrg"), """
                *dialogue default
                {
                	*25 m1_painsml
                	*31
                	*100
                	{
                		*TEXT "Help!"
                		*SUBTITLEDURATION 3
                		*SOUND ge_knight021
                		*COLOR 0x808080
                		*PLACEMENT 2
                	}
                }
                """);
            var knight = Dialogue.Load(directory.FullName, "dlg_knight");
            Assert.Equal(["dlg_knight", "default"], knight.Chain);
            Assert.Equal("m1_painsml", knight.Find(25)!.Sound);
            Assert.Equal("Sats_ground", knight.Find(20)!.Sound);

            // An empty value does not silence the parent's sound (Dlg_Vulture keeps Default's steps).
            Assert.Equal("fw_ground", knight.Find(31)!.Sound);

            Assert.Equal(new DialogueItem(100, "ge_knight021", "Help!", 3, 0x808080, 22, 2, 0), knight.Find(100));

            // SUBTITLE_DURATION is not a key the engine reads: the default holds.
            Assert.Equal(new DialogueItem(1, "", "Reinforcement", 3.5f, 0xFFFFFF, 22, 0, 0), knight.Find(1));
            Assert.Null(knight.Find(99));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("*dialogue\n{\n\t*20 a\n\t*20 b\n}\n")]
    [InlineData("*dialogue\n{\n\t*513 a\n}\n")]
    [InlineData("*animlist\n{\n\t*20 a\n}\n")]
    public void ABrokenDialogueIsRefused(string text)
    {
        var directory = Directory.CreateTempSubdirectory("reclave-dialogues");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "Broken.xrg"), text);
            Assert.Throws<InvalidDataException>(() => Dialogue.Load(directory.FullName, "Broken"));
            Assert.Throws<FileNotFoundException>(() => Dialogue.Load(directory.FullName, "None"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
