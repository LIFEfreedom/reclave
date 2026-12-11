using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class CampaignEquipmentTests
{
    [Theory]
    [InlineData("item_bolt_normal_20", 20, "ITEM_BOLT_NORMAL", "20 Bolts")]
    [InlineData("item_arrow_fire_120", 120, "ITEM_ARROW_FIRE", "120 Arrows")]
    [InlineData("item_potion_health_2", 2, "ITEM_POTION_HEALTH", "2 Potions")]
    [InlineData("armour_level1", 1, "ARMOUR_LEVEL1", "Armour")]
    [InlineData("weapon_staff_fire2", 1, "WEAPON_STAFF_FIRE2", "Staff")]
    public void QuantityPacksUseSharedLocalizedNameAndDescription(string id, int quantity, string key, string expected)
    {
        var label = key switch { "ITEM_BOLT_NORMAL" => "§p0 Bolts", "ITEM_ARROW_FIRE" => "§p0 Arrows", "ITEM_POTION_HEALTH" => "§p0 Potions", "ARMOUR_LEVEL1" => "Armour", _ => "Staff" };
        var text = new TextLocalization([new("ITEMNAME_" + key, label), new("ITEMDESC_" + key, "Description")]);
        var item = new CampaignItem(id, 0, 0, quantity, "", "", false);
        Assert.Equal(expected, text.Format(item.Name, quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal("Description", text.Format(item.Description));
    }

    internal static TemplateLibrary Templates() => TemplateLibrary.FromNodes(RegistryText.Parse("""
        *item_basic { *RPGCLASS melee *ITEMTYPE 0 *PRICE 40 *FLAGS keepaftermission }
        *item_upgrade { *CLASSNAME item_basic *PRICE 90 }
        *item_expensive { *CLASSNAME item_basic *PRICE 200 }
        *item_shield { *RPGCLASS shield *ITEMTYPE 0x101 *PRICE 10 *FLAGS keepaftermission }
        *armour_level1 { *RPGCLASS item *ITEMTYPE 0x200 *PRICE 50 *NUMITEMS 1 }
        *armour_level2 { *CLASSNAME armour_level1 *PRICE 150 *NUMITEMS 2 }
        *ammo_small { *RPGCLASS ammo *ITEMTYPE 0x110 *PRICE 10 *NUMITEMS 10 }
        *ammo_large { *CLASSNAME ammo_small *PRICE 20 *NUMITEMS 20 }
        *pickup_key { *RPGCLASS pickup *ITEMTYPE 0x184 *FLAGS questitem+unselectable }
        *pickup_fuse { *RPGCLASS pickup *ITEMTYPE 0x193 *FLAGS questitem+unselectable }
        """).Children);

    internal static CampaignDefinition Definition(bool noEquip = false, int threshold = 0, string music = "") => new(RegistryText.Parse($$"""
        *campaigns { *light { *EQUIPAFTERCHALLENGE {{threshold}} } }
        *challenges { *mission { *TYPE mission *NOEQUIP {{(noEquip ? 1 : 0)}} *MUSIC_ATMOSPHERE "{{(music.Length > 0 ? music + "_A" : "")}}" *MUSIC_BATTLE "{{(music.Length > 0 ? music + "_B" : "")}}" *CHARACTER paladin+archer { *MAP Mission } } }
        *newgame_light
        {
            *CAMPAIGN light { *mission }
            *GOLD 100
            *CHARACTERS
            {
                *paladin { *AVAILABLE 1 *ITEMS { *item_basic "" *item_shield "" }
                    *AVAILABLEITEMS { *item_basic "" *item_upgrade "" *item_expensive "" *armour_level1 "" *armour_level2 "" *ammo_small "" *ammo_large "" } }
                *archer { *AVAILABLE 1 *ITEMS { *item_shield } *AVAILABLEITEMS { *item_basic "" *item_upgrade "" } }
            }
        }
        """));

    private static CampaignProgress Progress()
    {
        var definition = Definition(); var progress = new CampaignProgress(definition, definition.NewGame("light", 1));
        Assert.True(progress.Select("mission", "paladin"));
        Assert.True(progress.SelectPlayerCharacter(0, "paladin"));
        Assert.True(progress.SelectPlayerCharacter(1, "paladin"));
        return progress;
    }

    [Fact]
    public void ValidationRejectsUnknownSavedItemsAndMissingArmourBodiesIncludingOtherClients()
    {
        var progress = Progress(); var shop = new CampaignEquipment(Templates());
        var heroes = TemplateLibrary.FromNodes(RegistryText.Parse("*Player_paladin {} *Player_archer {}").Children);
        Assert.Throws<InvalidDataException>(() => shop.Validate(progress, heroes)); // Доступная броня без соответствующего тела.
        var allHeroes = TemplateLibrary.FromNodes(RegistryText.Parse("*Player_paladin {} *Player_paladinA1 {} *Player_paladinA2 {} *Player_archer {}").Children);
        shop.Validate(progress, allHeroes);
        progress.SetPlayerItems(1, ["unknown_saved_item"]);
        Assert.Throws<InvalidDataException>(() => shop.Validate(progress, allHeroes));
    }

    // ReviewV12 H12-3: such an item, picked up and kept, threw when the mission was won.
    [Fact]
    public void AnItemReadsItsNumbersAsTheServersItemDoes()
    {
        var templates = TemplateLibrary.FromNodes(RegistryText.Parse("""
            *item_odd { *RPGCLASS melee *ITEMTYPE "0x0 sword" *PRICE "40 gold" *NUMITEMS many *FLAGS keepaftermission }
            """).Children);
        var item = new CampaignEquipment(templates).Item("item_odd")!;
        var rpg = Assert.IsType<RpgMelee>(new RpgFactory(templates).Create("item_odd"));
        Assert.Equal((0, 40, 0), (item.Type, item.Price, item.Quantity));
        Assert.Equal((rpg.ItemType, rpg.Price), (item.Type, item.Price));
    }

    [Fact]
    public void PurchaseReplacesTypeUsesOldPriceAndSellingRefundsWithoutChangingWealth()
    {
        var progress = Progress(); var shop = new CampaignEquipment(Templates());
        Assert.Equal(50, shop.FreeGold(progress, 0));
        Assert.True(shop.Buy(progress, 0, "ITEM_UPGRADE"));
        Assert.Equal(0, shop.FreeGold(progress, 0)); Assert.Equal(100, progress.Gold);
        Assert.Equal(["item_shield", "item_upgrade"], progress.PlayerItems(0));
        Assert.False(shop.Buy(progress, 0, "item_expensive"));
        Assert.True(CampaignEquipment.Sell(progress, 0, "ITEM_UPGRADE"));
        Assert.Equal(90, shop.FreeGold(progress, 0)); Assert.Equal(100, progress.Gold);
        Assert.False(CampaignEquipment.Sell(progress, 0, "item_upgrade"));
    }

    [Fact]
    public void SameCharacterHasIndependentEquipmentAndSaveKeepsBothPlayers()
    {
        var progress = Progress(); var shop = new CampaignEquipment(Templates());
        Assert.True(shop.Buy(progress, 1, "armour_level1"));
        Assert.Equal("Player_paladinA1", shop.PlayerTemplate(progress, 1));
        Assert.Equal("Player_paladin", shop.PlayerTemplate(progress, 0));
        Assert.Equal(["item_basic", "item_shield"], progress.PlayerItems(0));
        var restored = new CampaignProgress(progress.Definition, CampaignSave.Decode(CampaignSave.Encode(progress.SaveState())));
        Assert.Equal(progress.PlayerItems(1), restored.PlayerItems(1));
        Assert.Equal("paladin", restored.PlayerCharacter(1));
        Assert.True(restored.SelectPlayerCharacter(1, "archer"));
        Assert.True(restored.SelectPlayerCharacter(1, "paladin"));
        Assert.Equal("Player_paladinA1", shop.PlayerTemplate(restored, 1));
        Assert.Equal(["item_basic", "item_shield"], restored.CharacterState("paladin")!.Find("ITEMS")!.Children.Select(i => i.Key));
    }

    [Fact]
    public void AvailabilityRequiresOpenChallengeAndUnknownCommandsDoNotAlterInventory()
    {
        var definition = Definition(); var state = definition.NewGame("light", 1);
        state.Find("CHARACTERS")!.Find("paladin")!.Find("AVAILABLEITEMS")!.SetValue("item_upgrade", "locked");
        var progress = new CampaignProgress(definition, state); progress.Select("mission", "paladin"); progress.SelectPlayerCharacter(0, "paladin");
        var shop = new CampaignEquipment(Templates()); var before = progress.PlayerItems(0);
        Assert.False(shop.Buy(progress, 0, "item_upgrade")); Assert.False(shop.Buy(progress, 0, "not_an_item"));
        Assert.False(CampaignEquipment.Sell(progress, 0, "shield_of_other_player"));
        Assert.Equal(before, progress.PlayerItems(0)); Assert.Equal(100, progress.Gold);
    }

    internal static Harness Harness(int clients = 2, bool udp = false, bool trusted = true, Func<TimeSpan>? clock = null)
    {
        var actors = RegistryText.Parse("""
            *Player_paladin { *CLASSNAME Character *RPGOBJECT char { *ITEM0 item_expensive } }
            *Player_paladinA1 { *CLASSNAME Player_paladin }
            *Player_paladinA2 { *CLASSNAME Player_paladin }
            *Player_archer { *CLASSNAME Character *RPGOBJECT char }
            """);
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "campaign-shop-no-install"), TemplateLibrary.FromNodes(actors.Children), Templates());
        foreach (var name in new[] { "Campaign", "Mission" })
        { files.AddWorld(name, TestBsp.RoomWorld([("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")], [("CLASSNAME", "Info_Player_Start")])); }
        return new Harness(clients, clock is null ? null : new ServerNetworkOptions { Clock = clock }, files: files, level: [], world: "Initial", udp: udp, trusted: trusted);
    }

    // ReviewV11 C11-2, ReviewV10 C-11: the commands shared the eight chat lines' credit, so a player who
    // leafed through the items fast lost some of them without a word, and the readiness with them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryPressOnTheEquipmentScreenReachesTheServer(bool trusted)
    {
        using var harness = Harness(trusted: trusted); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        harness.Clients[0].GameCommand("challenge mission"); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);

        // Five presses a second for eight seconds, then a burst faster than any hand.
        var sent = 0;
        void Press() => harness.Clients[0].GameCommand(sent++ % 2 == 0 ? "equip_buy item_upgrade" : "equip_buy item_basic");
        for (var i = 0; i < 40; i++) { Press(); harness.Frame(4); }
        Assert.Equal(sent, game.Records[0].EquipmentCommands);
        // The queue of the process takes sixteen messages a frame: the rest come in the next ones.
        for (var i = 0; i < 21; i++) { Press(); }
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(0); harness.Frame(4);
        Assert.Equal(sent, game.Records[0].EquipmentCommands);
        Assert.Contains("item_upgrade", game.Campaign!.PlayerItems(0));
        Assert.True(game.Records[0].EquipmentReady);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(12, game.CampaignPhase);
    }

    // X-9: the host's own presses have no limit at all, so more of them than a guest's credit come through
    // without a tick or a moment passing.
    [Fact]
    public void TheHostsOwnCommandsAreNeverDropped()
    {
        using var harness = Harness(clock: () => TimeSpan.Zero); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        const int Sent = ClientRules.GameCommandBurst + 20;
        for (var i = 0; i < Sent; i++) { harness.Clients[0].GameCommand("equip_buy item_basic"); }
        // The queue of the process takes sixteen messages a frame.
        for (var i = 0; i < 8; i++) { harness.Frame(0); }
        Assert.Equal(Sent, game.Records[0].EquipmentCommands);
    }

    // X-4: a readiness repeated by the window and a change of the hero published the whole campaign once
    // more than needed. X-3: the count of failed saves tells the window which one an error belongs to.
    [Fact]
    public void AnEquipmentCommandPublishesTheCampaignOnceAndARepeatedReadinessNotAtAll()
    {
        using var harness = Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load(); harness.Frame(4);
        ClientRegistry Registry() => harness.World.PlayerOf(1)!.Registry;
        int Published(string command)
        {
            var before = Registry().Version(2);
            harness.World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientGameCommand, 1, Data: command));
            return Registry().Version(2) - before;
        }

        Assert.Equal(1, Published("cmd nextcharacter"));
        Assert.Equal(1, Published("cmd equipnext"));
        Assert.True(game.Records[1].EquipmentReady);
        Assert.Equal(0, Published("cmd equipnext"));
        Assert.True(game.Records[1].EquipmentReady);

        var directory = Directory.CreateTempSubdirectory("campaign-failures-");
        try
        {
            // A directory cannot be written as a file: the last readiness fails to save and all are unready.
            game.CampaignSavePath = directory.FullName;
            for (var failures = 1; failures <= 2; failures++)
            {
                harness.World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientGameCommand, 1, Data: "cmd equipnext"));
                harness.World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: "cmd equipnext"));
                Assert.Equal(8, game.CampaignPhase);
                Assert.False(game.Records[1].EquipmentReady);
                Assert.Equal(failures, Registry().GetInt(0, "CAMPAIGNSAVEFAILURES"));
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void AuthenticatedShopCommandsGrantGearAndKeepOtherClientIndependent()
    {
        using var harness = Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        harness.Clients[0].GameCommand("challenge mission"); harness.Frame(0); harness.Load(); harness.Frame(4);
        var first = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        Assert.Contains(first.Rpg.Inventories[0].Items, i => i.Name == "item_basic");
        Assert.DoesNotContain(first.Rpg.Inventories[0].Items, i => i.Name == "item_expensive");
        harness.Clients[1].GameCommand("equip_buy armour_level1"); harness.Frame(4);
        Assert.Equal("Player_paladinA1", game.Records[1].Character);
        Assert.Equal("Player_paladin", game.Records[0].Character);
        Assert.Equal(50, harness.Clients[0].World.Registry.GetInt(0, "FREEGOLD"));
        Assert.Equal(0, harness.Clients[1].World.Registry.GetInt(0, "FREEGOLD"));
        harness.Clients[0].GameCommand("equip_buy ammo_small"); harness.Frame(0);
        harness.Clients[0].GameCommand("equip_buy ammo_large"); harness.Frame(0);
        var ammo = Assert.Single(first.Rpg.Inventories[1].Items, i => i.ItemType == 0x110);
        Assert.Equal(20, ammo.NumItems); // Замена, без накопления количества из прежней покупки.
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(12, game.CampaignPhase);
        Assert.False(game.BuyCampaignItem(0, "item_expensive"));
        harness.Clients[0].GameCommand("gui_next 12"); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(9, game.CampaignPhase);
        Assert.All(game.Records.Values, record => Assert.Equal("Spectator", harness.World[record.Object]!.ClassName));
        harness.Clients[0].GameCommand("gui_next 9"); harness.Frame(4);
        Assert.Equal(2, game.CampaignPhase);
        var second = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        Assert.Contains(second.Rpg.Inventories[2].Items, i => i.Name == "armour_level1");
        Assert.Contains(Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]).Rpg.Inventories[1].Items, i => i.Name == "ammo_large");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HostCanReturnFromEquipmentToMapAfterSavingPurchases(bool udp)
    {
        using var harness = Harness(2, udp); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        var definition = Definition();
        game.StartCampaign(definition, "light", 1); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        Assert.True(game.BuyCampaignItem(0, "item_upgrade"));
        Assert.Equal(100, game.Campaign!.Gold);
        Assert.Equal(["item_shield", "item_upgrade"], game.Campaign.PlayerItems(0));

        var directory = Path.Combine(Path.GetTempPath(), "campaign-equipment-back-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            game.CampaignSavePath = directory;
            harness.Clients[1].GameCommand("gui_prev 8"); harness.Frame(4);
            Assert.Equal(8, game.CampaignPhase); Assert.False(game.Campaign.QuitToMenu);
            Assert.All(harness.Clients, client => Assert.Equal(0, client.World.Registry.GetInt(0, "CAMPAIGNMENU")));

            harness.Clients[0].GameCommand("gui_prev 8");
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return harness.World.PlayerOf(0) is { } player
                    && !string.IsNullOrEmpty(player.Registry.Get(0, "CAMPAIGNSAVEERROR"));
            }));
            Assert.Equal(8, game.CampaignPhase); Assert.False(game.Campaign.QuitToMenu);
            Assert.Equal(100, game.Campaign.Gold);
            Assert.Equal(["item_shield", "item_upgrade"], game.Campaign.PlayerItems(0));
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return harness.Clients.All(client => !string.IsNullOrEmpty(client.World.Registry.Get(0, "CAMPAIGNSAVEERROR")));
            }));

            var savePath = Path.Combine(directory, "retry.save");
            game.CampaignSavePath = savePath;
            harness.Clients[0].GameCommand("gui_prev 8");
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return game.CampaignPhase == 5 && harness.Clients.All(client =>
                    client.World.Registry.GetInt(0, "CAMPAIGNPHASE") == 5
                    && client.World.Registry.GetInt(0, "CAMPAIGNMENU") == 0);
            }));
            // Фаза в реестре ещё не значит, что клиент загрузил карту, а команда до загрузки пересеклась бы со сменой мира.
            harness.Load();
            Assert.False(game.Campaign!.QuitToMenu);
            Assert.Equal(100, game.Campaign.Gold);
            Assert.False(game.Campaign.IsCompleted("mission"));
            Assert.Equal(["item_shield", "item_upgrade"], game.Campaign.PlayerItems(0));
            Assert.True(File.Exists(savePath));
            var saved = new CampaignProgress(definition, CampaignSave.Load(savePath));
            Assert.Equal(game.Campaign.Gold, saved.Gold);
            Assert.False(saved.IsCompleted("mission"));
            Assert.Equal(game.Campaign.PlayerItems(0), saved.PlayerItems(0));

            harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
            Assert.Equal(5, game.CampaignPhase);
            harness.Clients[0].GameCommand("challenge mission");
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return game.CampaignPhase == 8 && harness.Clients.All(client => client.World.Registry.GetInt(0, "CAMPAIGNPHASE") == 8);
            }));
            harness.Load();
            harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
            Assert.Equal(8, game.CampaignPhase);
            harness.Clients[1].GameCommand("cmd equipnext");
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return game.CampaignPhase == 12;
            }));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void FadeCharacterShowsTheEquipmentWorldAndHidesTheHeroOnStart()
    {
        // GC:1004C365 команда 19: 1 — m_Data[2] объекта игры (мир рисуется, GC:10040895); 0 — модель 0 героя.
        using var harness = Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        Assert.False(game.FadeCampaignCharacter(0, "1"));
        harness.Clients[0].GameCommand("challenge mission"); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        Assert.All(harness.Clients, client => Assert.Equal(0, client.World.Registry.GetInt(0, "EQUIPCHARACTERSHOWN")));
        harness.Clients[0].GameCommand("equip_fadecharacter 1"); harness.Frame(4);
        Assert.All(harness.Clients, client => Assert.Equal(1, client.World.Registry.GetInt(0, "EQUIPCHARACTERSHOWN")));
        var hero = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var other = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        // У тестовых шаблонов нет MODEL: модель задаётся явно.
        var body = harness.World.Resources.GetOrAdd("XMD:TestHero");
        hero.Core.SetModel(0, body); other.Core.SetModel(0, body); harness.Frame(4);
        Assert.Equal(body, harness.Clients[0].World[hero.Index]!.Core.Model0);
        harness.Clients[0].GameCommand("equip_fadecharacter 0"); harness.Frame(4);
        Assert.Equal(0, hero.Core.Model0);
        Assert.NotEqual(0, other.Core.Model0);
        Assert.Equal(0, harness.Clients[0].World[hero.Index]!.Core.Model0);
        Assert.False(game.FadeCampaignCharacter(0, "x"));
        // ReviewV10 C-5: the other one still chooses, so the hero comes back for the waiting screen.
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        Assert.Equal(body, harness.Clients[0].World[hero.Index]!.Core.Model0);
        game.LoadCampaign(game.Campaign!); harness.Load(); harness.Frame(4);
        Assert.Equal(5, game.CampaignPhase);
        Assert.All(harness.Clients, client => Assert.Equal(0, client.World.Registry.GetInt(0, "EQUIPCHARACTERSHOWN")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void OnlyVictoryKeepsCollectedGearAndLeavesConsumablePurchases(int result)
    {
        using var harness = Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        Assert.True(game.BuyCampaignItem(0, "ammo_small"));
        Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8));
        Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load();
        Assert.True(game.AdvanceCampaign(0, 9)); harness.Frame();
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        actor.Rpg.RemoveItem("item_basic"); actor.Rpg.RemoveItem("ammo_small");
        actor.Rpg.GiveItem(Assert.IsAssignableFrom<RpgItem>(new RpgFactory(Templates()).Create("item_upgrade")));
        harness.World.Send(game.Index, new ObjectMessage(0x128, result)); harness.Frame(22);
        Assert.Equal(10, game.CampaignPhase);
        Assert.Contains(result == 1 ? "item_upgrade" : "item_basic", game.Campaign!.PlayerItems(0));
        Assert.DoesNotContain(result == 1 ? "item_basic" : "item_upgrade", game.Campaign.PlayerItems(0));
        Assert.Contains("ammo_small", game.Campaign.PlayerItems(0));
        Assert.Equal(["item_basic", "item_shield"], game.Campaign.PlayerItems(1));
        var restored = new CampaignProgress(game.Campaign.Definition, CampaignSave.Decode(CampaignSave.Encode(game.Campaign.SaveState())));
        Assert.Equal(game.Campaign.PlayerItems(0), restored.PlayerItems(0));
    }

    [Fact]
    public void DepartureOfUnreadyClientAllowsRemainingReadyClientToContinue()
    {
        using var harness = Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[1].Disconnect("bye"); harness.Frame(4);
        Assert.Equal(12, game.CampaignPhase);
    }

    [Fact]
    public void EveryPlayerLearnsHowManyOthersTheEquipmentWaitsFor()
    {
        using var harness = Harness(clients: 3); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        Assert.All(harness.Clients, c => Assert.Equal(2, c.World.Registry.GetInt(0, "EQUIPMENTWAITING")));

        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        Assert.Equal(1, harness.Clients[0].World.Registry.GetInt(0, "EQUIPMENTWAITING"));
        Assert.Equal(2, harness.Clients[1].World.Registry.GetInt(0, "EQUIPMENTWAITING"));
        Assert.Equal(1, harness.Clients[2].World.Registry.GetInt(0, "EQUIPMENTWAITING"));
    }

    [Fact]
    public void ALeavingPlayerIsNamedOnEveryScreenForAFewSeconds()
    {
        using var harness = Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        var name = game.Records[1].Name;
        Assert.Equal("", harness.Clients[0].World.Registry.Get(0, "CAMPAIGNNOTICE") ?? "");

        harness.Clients[1].Disconnect("bye"); harness.Frame(4);
        // A key and the name, not the text: an English edition's font has no Cyrillic.
        Assert.Equal("§LREMAKE_PLAYERLEFT", harness.Clients[0].World.Registry.Get(0, "CAMPAIGNNOTICE"));
        Assert.Equal(name, harness.Clients[0].World.Registry.Get(0, "CAMPAIGNNOTICENAME"));
        Assert.Equal($"Player {name} has left", CampaignWindow.NoticeText(harness.Clients[0].World.Registry, new TextLocalization([], language: RemakeStrings.English)));
        Assert.Equal($"Игрок {name} отключился", CampaignWindow.NoticeText(harness.Clients[0].World.Registry, new TextLocalization([], language: RemakeStrings.Russian)));
        Assert.Equal(0, harness.Clients[0].World.Registry.GetInt(0, "EQUIPMENTWAITING"));
        // 200 ticks from the departure; the registry that clears the line reaches the client a frame later.
        harness.Frame(200); harness.Frame(4);
        Assert.Equal("", harness.Clients[0].World.Registry.Get(0, "CAMPAIGNNOTICE"));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void OriginalRulesSkipEquipmentWithoutWaitingForClients(bool noEquip, int threshold)
    {
        using var harness = Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(noEquip, threshold), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load(); harness.Frame();
        Assert.Equal(12, game.CampaignPhase);
        Assert.All(game.Records.Values, r => Assert.True(r.EquipmentReady));
        if (noEquip)
        { Assert.DoesNotContain(Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]).Rpg.Inventories[0].Items, i => i.Name == "item_basic"); }
    }

    [Theory]
    [InlineData(3, false, 12)]
    [InlineData(4, false, 8)]
    [InlineData(4, true, 12)]
    public void ShopKeepsOriginalThresholdIncludingCutscenesAndNoEquip(int count, bool noEquip, int phase)
    {
        using var harness = Harness(1); harness.Load();
        var definition = Definition(noEquip, threshold: 3); var state = definition.NewGame("light", 1);
        for (var i = 1; i < count; i++) { state.Find("CAMPAIGN")!.SetValue("book" + i, "3,0,0"); }
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.LoadCampaign(new CampaignProgress(definition, state)); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(phase, game.CampaignPhase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BriefingCannotStartMissionBeforeClientsFinishLoading(bool udp)
    {
        using var harness = Harness(1, udp); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(Definition(), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(0, 12));
        Assert.True(harness.World.PausedForLoading); Assert.False(game.AdvanceCampaign(0, 9)); Assert.Equal(9, game.CampaignPhase);
        harness.Load(); Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.Equal("Mission", harness.Clients[0].World.WorldName);
        Assert.True(game.AdvanceCampaign(0, 9)); Assert.Equal(2, game.CampaignPhase);
    }
}
