using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class CampaignGoldTests
{
    [Theory]
    [InlineData(false, false, 50)]
    [InlineData(true, false, 50)]
    [InlineData(false, true, 45)]
    public void MaximumIncludesWaitingEnemiesGoldDropsAndAwardsAllPickedCoins(bool udp, bool forced, int maximum)
    {
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "gold-limit-no-install"),
            TemplateLibrary.FromNodes(RegistryText.Parse("*Player_Paladin { *CLASSNAME Character *RPGOBJECT char }").Children),
            TemplateLibrary.FromNodes(RegistryText.Parse("""
                *coin_test { *RPGCLASS coin *ITEMTYPE 0x301 *FLAGS autoactivate *NUMCOIN 5 }
                *potion_test { *RPGCLASS potion *ITEMTYPE 0x106 }
                """).Children));
        files.AddWorld("Campaign", TestBsp.RoomWorld([("CLASSNAME", "WorldSpawn")]));
        List<(string Key, string Value)[]> objects =
        [
            [("CLASSNAME", "WorldSpawn")],
            [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "-70,0,0")],
            [("CLASSNAME", "Character"), ("TARGETNAME", "enemy1"), ("FLAGS", "WaitSpawn"), ("DROPITEM", "coin_test"), ("ORIGIN", "50,50,0")],
            [("CLASSNAME", "Character"), ("TARGETNAME", "enemy2"), ("FLAGS", "WaitSpawn"), ("DROPITEM", "coin_test"), ("ORIGIN", "50,-50,0")],
            [("CLASSNAME", "Character"), ("FLAGS", "WaitSpawn"), ("DROPITEM", "potion_test"), ("ORIGIN", "50,0,0")],
        ];
        for (var i = 0; i < 8; i++)
        { objects.Add([("CLASSNAME", "Item"), ("RPGOBJECT", "coin_test"), ("FLAGS", "NoFall"), ("ORIGIN", "70,0,50")]); }
        files.AddWorld("Dungeon", TestBsp.RoomWorld([.. objects]));
        using var harness = new Harness(2, files: files, level: [], world: "Initial", udp: udp);
        harness.Load();
        var registry = RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges { *mission { *TYPE mission *CHARACTER paladin { *MAP Dungeon } } }
            *newgame_light { *CAMPAIGN Light { *mission } *GOLD 0 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """);
        if (forced) { registry.Find("CHALLENGES")!.Find("mission")!.SetValue("FORCEMAXGOLD", "45"); }
        var definition = new CampaignDefinition(registry);
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", 1); harness.Frame(0); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8));
        Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load();
        Assert.Equal(maximum, game.State.CoinLimit);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.AdvanceCampaign(0, 9)); harness.Frame(4);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.All(harness.Clients, c => Assert.Equal(maximum, CutscenePresentation.State(c.World).CoinLimit));
        foreach (var name in new[] { "enemy1", "enemy2" })
        {
            var enemy = Assert.IsType<CharacterObject>(Assert.Single(harness.World.FindAll(name)));
            harness.World.Send(enemy.Index, new ObjectMessage(GameMessages.WaitSpawn));
            enemy.Die(-1, DamageType.None);
            enemy.Die(-1, DamageType.None);
        }
        Assert.Equal(maximum, game.State.CoinLimit);
        var coins = harness.World.Objects.OfType<ItemObject>().Where(o => o.Item is RpgCoin).ToArray();
        Assert.Equal(10, coins.Length);
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        foreach (var coin in coins)
        {
            harness.World.Send(actor.Index, new ObjectMessage(GameMessages.GroundPickup, Sender: coin.Index, Data: coin.Item));
            harness.World.DeliverPosted();
        }
        Assert.Equal(maximum, actor.Coins);
        harness.Frame(4);
        Assert.True(harness.WaitFor(() => harness.Clients[0].World[actor.Index] is { } obj
            && MemoryMarshal.Read<CharacterState>(obj.State).HudCoins == maximum));
        harness.World.Send(game.Index, new ObjectMessage(0x128, 1)); harness.Frame(22);
        Assert.Equal(maximum, game.Campaign!.Gold);
        Assert.Equal((3, maximum, maximum), game.Campaign.Result("mission"));
        var restored = new CampaignProgress(definition, CampaignSave.Decode(CampaignSave.Encode(game.Campaign.SaveState())));
        Assert.Equal(maximum, restored.Gold);
        Assert.Equal((3, maximum, maximum), restored.Result("mission"));
    }
}
