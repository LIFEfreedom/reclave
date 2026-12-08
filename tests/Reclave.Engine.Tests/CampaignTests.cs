using Reclave.Formats.Registry;
using Reclave.Game;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CampaignTests
{
    internal static CampaignDefinition Definition() => new(RegistryText.Parse("""
        *campaigns { *Light { *maxgoldaward 175,archer } *Dark {} }
        *challenges
        {
            *l_m1 { *type mission *music_atmosphere light_a
                *character paladin { *map Dungeon *award challenge:l_m2,gold:75,character:archer,item:paladin:sword *specialaward_0 challenge:l_c1 }
                *character archer { *map Dungeon *award challenge:l_m2,gold:75 }
            }
            *l_m2 { *type mission *character paladin+archer { *map Outpost } }
            *l_c1 { *type survival }
            *intro { *type cutscene *map Intro *cutscene_length 1 }
        }
        *newgame_light
        {
            *campaign Light { *l_m1 }
            *gold 0
            *characters { *paladin { *available 1 *items { *shield } *availableitems { *sword l_m2 } } *archer { *available 0 } }
        }
        """));

    [Fact]
    public void EmptyResultOpensMissionAndCharacterVariantOverridesMapAndRewards()
    {
        var definition = Definition();
        var progress = new CampaignProgress(definition, definition.NewGame("Light", 1));
        Assert.True(progress.IsOpen("l_m1")); Assert.False(progress.IsCompleted("l_m1"));
        Assert.False(progress.Select("l_m2", "paladin"));
        Assert.False(progress.Select("l_m1", "archer"));
        Assert.True(progress.Select("L_M1", "PALADIN"));
        var challenge = definition.Challenge("l_m1", "paladin")!;
        Assert.Equal("Dungeon", challenge.GetValue("MAP"));
        Assert.Equal("light_a", challenge.GetValue("MUSIC_ATMOSPHERE"));
        Assert.Null(definition.Challenge("l_m1", "unknown"));
        // Полученные деревья не могут повредить общие данные/состояние новой игры.
        challenge.SetValue("MAP", "bad");
        Assert.Equal("Dungeon", definition.Challenge("l_m1", "paladin")!.GetValue("MAP"));
        progress.SaveState().SetValue("GOLD", "999"); Assert.Equal(0, progress.Gold);
    }

    [Fact]
    public void RewardsAreOnceOnlyAndLaterGoldUsesImprovement()
    {
        var definition = Definition(); var progress = new CampaignProgress(definition, definition.NewGame("light", 0));
        var challenge = definition.Challenge("l_m1", "paladin")!;
        progress.MarkStarted("l_m1"); progress.Win(challenge, 50, 100, 1);
        Assert.Equal(125, progress.Gold); Assert.True(progress.IsCompleted("l_m1"));
        Assert.True(progress.IsOpen("l_m2")); Assert.True(progress.IsOpen("l_c1"));
        Assert.Equal("", progress.CharacterState("paladin")!.Find("AVAILABLEITEMS")!.GetValue("sword"));
        Assert.Equal(["paladin", "archer"], progress.Characters("l_m2"));
        progress.Win(challenge, 40, 100, 1); Assert.Equal(125, progress.Gold);
        progress.Win(challenge, 100, 100, 1); Assert.Equal(175, progress.Gold);
        Assert.Equal((3, 100, 100), progress.Result("l_m1"));
        var restored = new CampaignProgress(definition, CampaignSave.Decode(CampaignSave.Encode(progress.SaveState())));
        restored.Win(challenge, 100, 100, 1); Assert.Equal(175, restored.Gold);
    }

    [Fact]
    public void BonusItemFoundOnAReplayOpensTheBonusMissionWithoutRepeatingGoldOrItems()
    {
        var definition = Definition(); var progress = new CampaignProgress(definition, definition.NewGame("Light", 1));
        Assert.Equal(["l_c1"], definition.BonusChallenges("l_m1"));
        Assert.Empty(definition.BonusChallenges("l_m2"));
        var challenge = definition.Challenge("l_m1", "paladin")!;
        Assert.Equal(CampaignBonus.None, progress.Bonus("l_m1"));
        progress.Win(challenge, 0, 0, 0);
        Assert.False(progress.IsOpen("l_c1")); Assert.Equal(75, progress.Gold);
        Assert.Equal(CampaignBonus.Hidden, progress.Bonus("l_m1"));
        Assert.Equal(CampaignBonus.None, progress.Bonus("l_m2"));
        // GC10049F75: повторная победа с найденным предметом открывает доп. миссию; gold/item — только в первый раз.
        var awards = progress.Win(challenge, 0, 0, 1);
        Assert.Equal(("challenge", "l_c1"), (Assert.Single(awards).Kind, awards[0].Target));
        Assert.True(progress.IsOpen("l_c1")); Assert.Equal(75, progress.Gold);
        Assert.Equal(CampaignBonus.Found, progress.Bonus("l_m1"));
        Assert.Empty(progress.Win(challenge, 0, 0, 1));
    }

    [Fact]
    public void NewGameAndSaveValidationRejectUnknownCampaignOrBadNumbers()
    {
        var definition = Definition();
        Assert.Throws<InvalidDataException>(() => definition.NewGame("other", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => definition.NewGame("Light", 3));
        var state = definition.NewGame("Light", 1); state.SetValue("GOLD", "nan");
        Assert.Throws<InvalidDataException>(() => new CampaignProgress(definition, state));
        state.SetValue("GOLD", "-1");
        Assert.Throws<InvalidDataException>(() => new CampaignProgress(definition, state));
    }

    [Fact]
    public void AwardEventsDescribeOnlyNewUnlocksAndFailurePreservesBestWithCurrentMaximum()
    {
        var definition = Definition(); var progress = new CampaignProgress(definition, definition.NewGame("Light", 1));
        var challenge = definition.Challenge("l_m1", "paladin")!;
        var awards = progress.Win(challenge, 100, 100, 1);
        Assert.Equal<string>(["challenge", "gold", "character", "item", "challenge"], awards.Select(a => a.Kind));
        Assert.Equal(75, Assert.Single(awards, a => a.Kind == "gold").Gold);
        Assert.Equal("sword", Assert.Single(awards, a => a.Kind == "item").Item);
        var restored = new CampaignProgress(definition, CampaignSave.Decode(CampaignSave.Encode(progress.SaveState())));
        Assert.Empty(restored.Win(challenge, 80, 80, 1));
        Assert.Equal((3, 100, 80), restored.Result("l_m1"));
        restored.RecordFailure("l_m1", 70);
        Assert.Equal((3, 100, 70), restored.Result("l_m1"));
        Assert.Equal(175, restored.Gold);
    }
}
