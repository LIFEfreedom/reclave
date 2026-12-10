using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

// ReviewV2 #136: POTION_HEALTH x1,5 на лёгкой сложности (rpg.md); оба пути —
// из инвентаря (ActivateItem) и с земли (автоактивируемый подбор).
public sealed class PotionHealTests
{
    [Theory]
    [InlineData(0, 80)]
    [InlineData(1, 60)]
    public void PotionHealsByDifficulty(int difficulty, int expected)
    {
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "potion-heal-no-install"),
            TemplateLibrary.FromNodes(RegistryText.Parse("*Player_Paladin { *CLASSNAME Character *RPGOBJECT char }").Children),
            TemplateLibrary.FromNodes(RegistryText.Parse("""
                *potion_test { *RPGCLASS potion *ITEMTYPE 0x106 *FLAGS autoactivate *NUMITEMS 1 *POTION_HEALTH 40 }
                """).Children));
        files.AddWorld("Campaign", TestBsp.RoomWorld([("CLASSNAME", "WorldSpawn")]));
        List<(string Key, string Value)[]> objects =
        [
            [("CLASSNAME", "WorldSpawn")],
            [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "-70,0,0")],
            [("CLASSNAME", "Item"), ("RPGOBJECT", "potion_test"), ("FLAGS", "NoFall"), ("ORIGIN", "70,0,50")],
        ];
        files.AddWorld("Dungeon", TestBsp.RoomWorld([.. objects]));
        using var harness = new Harness(2, files: files, level: [], world: "Initial");
        harness.Load();
        var registry = RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges { *mission { *TYPE mission *CHARACTER paladin { *MAP Dungeon } } }
            *newgame_light { *CAMPAIGN Light { *mission } *GOLD 0 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """);
        var definition = new CampaignDefinition(registry);
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", difficulty); harness.Frame(0); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8));
        Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.AdvanceCampaign(0, 9)); harness.Frame(4);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);

        // С земли: автоактивируемое зелье лечится подбором.
        actor.Rpg.Attribute("health").Current = 20;
        var ground = Assert.Single(harness.World.Objects.OfType<ItemObject>(), o => o.Item is RpgPotion);
        harness.World.Send(actor.Index, new ObjectMessage(GameMessages.GroundPickup, Sender: ground.Index, Data: ground.Item));
        harness.World.DeliverPosted();
        Assert.Equal(expected, actor.Rpg.Attribute("health").Current);

        // Из инвентаря: команда применения зелья.
        actor.Rpg.Attribute("health").Current = 20;
        var carried = Assert.IsType<RpgPotion>(new RpgFactory(files.RpgTemplates).Create("potion_test"));
        Assert.True(actor.Rpg.GiveItem(carried).Accepted);
        actor.Rpg.Attribute("wait").Current = 0;
        Assert.True(actor.ProcessControl(new ControlRecord(ControlType.ActivateItem, "0x106"u8)));
        Assert.Equal(expected, actor.Rpg.Attribute("health").Current);
    }
}
