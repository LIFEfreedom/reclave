using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CampaignPurchaseInputTests
{
    private const string Equipment = "*EQUIPMENT { *stock { *TYPE 256 *PRICE 100 *OWNED 0 *AVAILABLE 1 } *owned { *TYPE 256 *PRICE 60 *OWNED 1 *AVAILABLE 0 } *other { *TYPE 512 *PRICE 20 *OWNED 0 *AVAILABLE 1 } }";

    private static (CampaignWindow View, ClientRegistry Registry) Window(int client = 0, bool ready = false, Reclave.Game.CampaignDefinition? source = null)
    {
        var definition = source ?? CampaignEquipmentTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Channel(3).Add(RegistryText.Parse(Equipment).Find("EQUIPMENT")!); registry.Touch(3);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8);
        registry.Set(0, "CAMPAIGNHOST", 0); registry.Set(0, "EQUIPMENTREADY", ready ? 1 : 0); registry.Set(0, "FREEGOLD", 100);
        var view = new CampaignWindow(definition,
            RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization(new Dictionary<string, string>
            { ["MENU_MISCARROWS"] = "§p0 Arrows", ["MENU_MISCBOLTS"] = "§p0 Bolts", ["MENU_BACK"] = "Back", ["MENU_ENTERGAME"] = "Start game" }));
        view.Synchronize(registry, client);
        return (view, registry);
    }

    [Fact]
    public void IntroBlocksEquipmentInputAndOnlyCurrentVideoCanAdvanceTheScreen()
    {
        var (view, registry) = Window();
        var characterVideo = Assert.Single(view.CampaignVideos);
        Assert.Equal(CampaignEquipmentScreen.Intro, view.EquipmentScreen);
        Assert.False(view.EquipmentInputReady);
        Assert.Null(view.ConfirmCommand()); Assert.Null(view.HorizontalCommand(1)); Assert.Null(view.ReadyCommand());

        Assert.True(view.Back(out var introBack)); Assert.Null(introBack);
        Assert.Equal(CampaignEquipmentScreen.Intro, view.EquipmentScreen);
        view.CompleteEquipmentVideo(characterVideo);
        Assert.Equal(CampaignEquipmentScreen.Character, view.EquipmentScreen);
        Assert.Null(view.ConfirmCommand());
        Assert.Equal(CampaignEquipmentScreen.OpeningEquipment, view.EquipmentScreen);
        var equipmentVideo = Assert.Single(view.CampaignVideos, video => video.Surface == "*VIDEO_Gui_CharBird_02B");
        view.CompleteEquipmentVideo(characterVideo);
        Assert.Equal(CampaignEquipmentScreen.OpeningEquipment, view.EquipmentScreen);
        view.CompleteEquipmentVideo(equipmentVideo);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);

        view.MoveSelection(1);
        view.ConfirmCommand(); Assert.Equal(CampaignEquipmentScreen.Items, view.EquipmentScreen);
        Assert.True(view.Back(out var itemsBack)); Assert.Null(itemsBack);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        Assert.True(view.Back(out var equipmentBack)); Assert.Null(equipmentBack);
        Assert.Equal(CampaignEquipmentScreen.Character, view.EquipmentScreen);
        Assert.True(view.Back(out var characterBack)); Assert.Equal("gui_prev 8", characterBack);

        registry.Set(0, "CAMPAIGNPHASE", 9); view.Synchronize(registry, 0);
        registry.Set(0, "CAMPAIGNPHASE", 8); view.Synchronize(registry, 0);
        var restartedCharacterVideo = Assert.Single(view.CampaignVideos);
        Assert.NotEqual(characterVideo, restartedCharacterVideo);
        view.CompleteEquipmentVideo(characterVideo);
        Assert.Equal(CampaignEquipmentScreen.Intro, view.EquipmentScreen);
        view.CompleteEquipmentVideo(restartedCharacterVideo);
        Assert.Equal(CampaignEquipmentScreen.Character, view.EquipmentScreen);
        view.ConfirmCommand();
        var restartedEquipmentVideo = Assert.Single(view.CampaignVideos, video => video.Surface == "*VIDEO_Gui_CharBird_02B");
        Assert.NotEqual(equipmentVideo, restartedEquipmentVideo);
        view.CompleteEquipmentVideo(equipmentVideo);
        Assert.Equal(CampaignEquipmentScreen.OpeningEquipment, view.EquipmentScreen);
        view.CompleteEquipmentVideo(restartedEquipmentVideo);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void CategoryAndItemSelectionIsKeyboardDrivenForHostAndGuest(int client)
    {
        var view = EnterEquipment(Window(client).View);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        view.MoveSelection(1);
        Assert.Null(view.ItemCommand(true));

        view.ConfirmCommand();
        Assert.Equal(CampaignEquipmentScreen.Items, view.EquipmentScreen);
        Assert.Equal("owned", view.SelectedItem);
        Assert.Null(view.ItemCommand(true));
        view.HorizontalCommand(1);
        Assert.Equal("", view.SelectedItem);
        Assert.Equal("equip_sell owned", view.ItemCommand(true));
        view.HorizontalCommand(1);
        Assert.Equal("stock", view.SelectedItem);
        Assert.Equal("equip_buy stock", view.ItemCommand(true));
        Assert.Equal("equip_buy stock", view.ConfirmCommand());
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);

        view.MoveSelection(1);
        view.ConfirmCommand();
        Assert.Equal(CampaignEquipmentScreen.Items, view.EquipmentScreen);
        Assert.Equal("", view.SelectedItem);
        view.HorizontalCommand(1);
        Assert.Equal("other", view.SelectedItem);
        Assert.Equal("equip_buy other", view.ConfirmCommand());
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
    }

    [Fact]
    public void PurchaseNeedsGoldAfterSameTypeRefundAndKeepsItemsOpenWhenBlocked()
    {
        var (blocked, blockedRegistry) = Window();
        blockedRegistry.Set(0, "FREEGOLD", 39); // 39 + 60 refund is one short of the 100 price.
        blocked.Synchronize(blockedRegistry, 0);
        EnterEquipment(blocked);
        blocked.MoveSelection(1);
        blocked.ConfirmCommand();
        blocked.HorizontalCommand(-1);
        Assert.Equal("stock", blocked.SelectedItem);
        Assert.Null(blocked.ConfirmCommand());
        Assert.Equal(CampaignEquipmentScreen.Items, blocked.EquipmentScreen);

        var (affordable, affordableRegistry) = Window();
        affordableRegistry.Set(0, "FREEGOLD", 40); // 40 + 60 refund exactly covers the price.
        affordable.Synchronize(affordableRegistry, 0);
        EnterEquipment(affordable);
        affordable.MoveSelection(1);
        affordable.ConfirmCommand();
        affordable.HorizontalCommand(-1);
        Assert.Equal("stock", affordable.SelectedItem);
        Assert.Equal("equip_buy stock", affordable.ConfirmCommand());
        Assert.Equal(CampaignEquipmentScreen.Equipment, affordable.EquipmentScreen);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ReadyWaitsForOutroThenQueuesEquipNextExactlyOnce(int client)
    {
        var (view, registry) = Window(client);
        EnterEquipment(view);
        view.Synchronize(registry, client);
        Assert.Equal("equip_fadecharacter 1", view.Update(0, registry));
        Assert.Equal("equip_fadecharacter 0", view.ConfirmCommand());
        Assert.Equal(CampaignEquipmentScreen.Outro, view.EquipmentScreen);
        var departureVideo = Assert.Single(view.CampaignVideos, video => video.Surface == "*VIDEO_Gui_CharBird_02C");
        Assert.Null(view.Update(1, registry));
        view.CompleteEquipmentVideo(departureVideo);
        Assert.Equal("cmd equipnext", view.Update(2, registry));
        Assert.Null(view.Update(3, registry));
        view.CompleteEquipmentVideo(departureVideo);
        Assert.Null(view.Update(4, registry));
    }

    // ReviewV10 C-5: a guest joined during the departure video of the last player to choose, the mission
    // did not start, and the window stayed on the video's last frame.
    [Fact]
    public void AGuestWhoJoinsDuringTheDepartureVideoBringsTheWaitingScreen()
    {
        var (view, registry) = Window();
        EnterEquipment(view);
        Assert.Equal("equip_fadecharacter 1", view.Update(0, registry));
        Assert.Equal("equip_fadecharacter 0", view.ConfirmCommand());
        registry.Set(0, "EQUIPMENTWAITING", 1); view.Synchronize(registry, 0);
        Assert.Equal(CampaignEquipmentScreen.Outro, view.EquipmentScreen);
        view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
        Assert.Equal("cmd equipnext", view.Update(2, registry));
        registry.Set(0, "EQUIPMENTREADY", 1); view.Synchronize(registry, 0);
        Assert.True(view.EquipmentWaiting);
        Assert.DoesNotContain(view.CampaignVideos, video => video.Surface == "*VIDEO_Gui_CharBird_02C");
    }

    [Theory]
    [InlineData(45, "stock", "equip_buy stock")]
    [InlineData(298, "", "equip_sell owned")]
    public void ClickingEitherCategoryArrowCyclesItemsWithoutStartingTheMission(int x, string selected, string command)
    {
        var view = EnterEquipment(Window().View);
        var point = new System.Numerics.Vector2(x, 65);
        view.Hover(point);
        Assert.Null(view.Pointer(point, true));
        Assert.Equal(command, view.Pointer(point, false));
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        Assert.Equal(selected, view.SelectedItem);
    }

    // ReviewV10 C-2: the list hung from its selected row, so pointing at a row scrolled it.
    [Fact]
    public void PointingAtARowOfALongListDoesNotScrollIt()
    {
        var (view, registry) = Window();
        var items = new RegistryNode("EQUIPMENT", "");
        for (var i = 0; i < 10; i++)
        { items.Add(TestWorld.Node("item" + i, ("TYPE", "256"), ("PRICE", "100"), ("NAME", "item" + i), ("OWNED", "0"), ("AVAILABLE", "1"))); }
        registry.Channel(3).SetChild(0, items); registry.Touch(3); view.Synchronize(registry, 0);
        EnterEquipment(view); view.MoveSelection(1); view.ConfirmCommand();
        Assert.Equal(CampaignEquipmentScreen.Items, view.EquipmentScreen);
        while (view.SelectedItem != "item9") { view.MoveSelection(1); }
        string[] end = ["item3", "item4", "item5", "item6", "item7", "item8", "item9"];
        Assert.Equal(end, Shown());
        for (var i = 0; i < 4; i++)
        {
            view.Hover(new Vector2(100, 65 + 25));
            Assert.Equal(end, Shown());
            Assert.Equal("item4", view.SelectedItem);
        }
        view.MoveSelection(-2);
        Assert.Equal("item2", view.SelectedItem); Assert.Equal("item2", Shown()[0]);

        string[] Shown()
        {
            var overlay = new Overlay(); view.Render(registry, overlay, 0);
            return [.. overlay.Labels.Where(label => label.Position.Y < 240 && label.Text.StartsWith("item", StringComparison.Ordinal)).OrderBy(label => label.Position.Y).Select(label => label.Text).Distinct()];
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void OriginalSlotsGroupAmmoAndKeepPurchasesAndBackInsideTheSubmenu(int client)
    {
        var data = RegistryText.Parse("""
            *campaigns { *light {} } *challenges {}
            *characters { *archer {
                *ITEMSLOT0 0x020,GUI_ICON_BOWS32
                *ITEMSLOT1 0x8120,GUI_ICON_ARROWS32:§LMENU_MISCARROWS
                *ITEMSLOT2 0x021,GUI_ICON_CROSSBOWS32
                *ITEMSLOT3 0x8110,GUI_ICON_ARROWS32:§LMENU_MISCBOLTS
                *ITEMSLOT4 0x009,GUI_ICON_DAGGERS32
                *ITEMSLOT5 0x106,GUI_ICON_POTIONS32
                *ITEMSLOT6 0x200,GUI_ICON_ARMOURS32
                *SUBSLOT0 0x110,GUI_ICON_BOLT_NORMAL
                *SUBSLOT1 0x112,GUI_ICON_BOLT_POISON
                *SUBSLOT2 0x111,GUI_ICON_BOLT_MAGIC
                *SUBSLOT3 0x120,GUI_ICON_ARROW_BURST
                *SUBSLOT4 0x121,GUI_ICON_ARROW_FIRE
                *SUBSLOT5 0x122,GUI_ICON_ARROW_GRENADE
                *SUBSLOT6 0x123,GUI_ICON_ARROW_SNIPER
                *SUBSLOT7 0x124,GUI_ICON_ARROW_MAGIC
                *SUBSLOT8 0x125,GUI_ICON_ARROWS32,locked
            } }
            """);
        var state = CampaignEquipmentTests.Definition().NewGame("light", 1); state.Key = "newgame_light"; data.Add(state);
        var (view, registry) = Window(client, source: new Reclave.Game.CampaignDefinition(data));
        var catalog = new RegistryNode("EQUIPMENT", "");
        (string Name, int Type, int Quantity)[] items = [("bow", 0x20, 1), ("crossbow", 0x21, 1), ("dagger", 9, 1), ("potion", 0x106, 2), ("armour", 0x200, 1),
            ("normal", 0x120, 240), ("fire", 0x121, 50), ("grenade", 0x122, 25), ("sniper", 0x123, 60), ("magic", 0x124, 30),
            ("bolts", 0x110, 240), ("poison", 0x112, 50), ("magicbolts", 0x111, 50)];
        foreach (var (name, type, quantity) in items)
        { catalog.Add(TestWorld.Node(name, ("TYPE", type.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("PRICE", "10"), ("NAME", name), ("QUANTITY", quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("OWNED", "1"), ("AVAILABLE", "1"))); }
        catalog.Add(TestWorld.Node("normal120", ("TYPE", "288"), ("PRICE", "60"), ("NAME", "normal120"), ("QUANTITY", "120"), ("OWNED", "0"), ("AVAILABLE", "1")));
        registry.Channel(3).SetChild(0, catalog); registry.Touch(3); registry.Set(0, "CHARACTER", "archer"); view.Synchronize(registry, client);
        EnterEquipment(view);
        var main = new Overlay(); view.Render(registry, main, 0);
        Assert.Contains(main.Labels, label => label.Text == "405 Arrows" && label.Position.Y == 85);
        Assert.Contains(main.Labels, label => label.Text == "340 Bolts" && label.Position.Y == 135);
        Assert.Equal(7, main.Icons.Count);
        Assert.All(main.Icons, icon => Assert.True(icon.Y + icon.W < 273));
        Assert.Contains(main.Labels, label => label.Text == "Start game" && label.Position.Y == 278);
        Assert.DoesNotContain(main.Labels, label => label.Text == "normal");

        view.MoveSelection(2); Assert.Null(view.ConfirmCommand());
        Assert.Equal(CampaignEquipmentScreen.Ammo, view.EquipmentScreen);
        Assert.Null(view.ReadyCommand());
        var arrows = new Overlay(); view.Render(registry, arrows, 0);
        Assert.Equal(5, arrows.Icons.Count); // locked SUBSLOT8 не показывается.
        Assert.Contains(arrows.Labels, label => label.Text == "Back");
        Assert.DoesNotContain(arrows.Labels, label => label.Text == "Start game" || label.Text == "bolts");
        Assert.Null(view.HorizontalCommand(1)); Assert.Equal("normal120", view.SelectedItem);
        view.Hover(new Vector2(100, 65)); // Повторное наведение не отменяет выбранный пакет.
        Assert.Equal("normal120", view.SelectedItem);
        Assert.Equal("equip_buy normal120", view.ConfirmCommand());
        Assert.Equal(CampaignEquipmentScreen.Ammo, view.EquipmentScreen);
        catalog.Find("normal")!.SetValue("OWNED", "0"); catalog.Find("normal120")!.SetValue("OWNED", "1");
        registry.Touch(3); view.Synchronize(registry, client);
        var back = new Vector2(100, 190); view.Pointer(back, true); Assert.Null(view.Pointer(back, false));
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        var updated = new Overlay(); view.Render(registry, updated, 0);
        Assert.Contains(updated.Labels, label => label.Text == "285 Arrows");
        Assert.Null(view.ConfirmCommand()); Assert.Equal(CampaignEquipmentScreen.Ammo, view.EquipmentScreen);
        Assert.True(view.Back(out _));
        var bolts = new Vector2(100, 140); view.Pointer(bolts, true); Assert.Null(view.Pointer(bolts, false));
        Assert.Equal(CampaignEquipmentScreen.Ammo, view.EquipmentScreen);
        var boltMenu = new Overlay(); view.Render(registry, boltMenu, 0);
        Assert.Equal(3, boltMenu.Icons.Count);
        Assert.Equal([60f, 85f, 110f], boltMenu.Labels.Where(label => label.Text is "bolts" or "poison" or "magicbolts").Select(label => label.Position.Y));
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Text, Vector2 Position)> Labels { get; } = [];
        public List<Vector4> Icons { get; } = [];
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) { }
        public void AdditiveImage(string name, Vector4 rectangle, uint color, Vector4? source = null)
        { if (name.StartsWith("GUI_ICON", StringComparison.Ordinal)) { Icons.Add(rectangle); } }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string value, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) => Labels.Add((value, position));
    }

    private static CampaignWindow EnterEquipment(CampaignWindow view)
    {
        var characterVideo = Assert.Single(view.CampaignVideos);
        view.CompleteEquipmentVideo(characterVideo);
        Assert.Equal(CampaignEquipmentScreen.Character, view.EquipmentScreen);
        Assert.Null(view.ConfirmCommand());
        var equipmentVideo = Assert.Single(view.CampaignVideos, video => video.Surface == "*VIDEO_Gui_CharBird_02B");
        view.CompleteEquipmentVideo(equipmentVideo);
        return view;
    }
}
