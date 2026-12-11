using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The arena's choice of a side, a character and its items (decisions.md 44): the catalog both ends
/// read from the install, the window selectclass on the client and the server's command loadout.
/// </summary>
public sealed class ArenaLoadoutTests
{
    private const string Campaign = """
        *campaigns { *light { } *dark { } }
        *challenges { *mission { *TYPE mission } }
        *characters
        {
            *paladin { *ITEMSLOT0 0x000,GUI_ICON_SWORDS32 *ITEMSLOT1 0x101,GUI_ICON_SHIELDS32 *ITEMSLOT2 "0x8110,GUI_ICON_ARROWS32:§LMENU_MISCBOLTS" *ITEMSLOT3 0x200,GUI_ICON_ARMOURS32 *SUBSLOT0 0x110,GUI_ICON_BOLT_NORMAL,l_m9 }
            *assassin { *ITEMSLOT0 0x009,GUI_ICON_DAGGERS32 *ITEMSLOT1 0x106,GUI_ICON_POTIONS32 }
            *9320 { *ITEMSLOT0 0x106,GUI_ICON_POTIONS32 }
            *druid { *ITEMSLOT0 0x010,GUI_ICON_STAFFS32 }
        }
        *newgame_light
        {
            *CAMPAIGN light { *mission }
            *CHARACTERS
            {
                *paladin { *AVAILABLE 1 *ITEMS { *item_basic "" }
                    *AVAILABLEITEMS { *item_upgrade l_m3 *item_basic "" *item_shield l_m4 *armour_level1 "" *armour_level2 l_m9 *bolts_small "" *bolts_large l_m9 } }
                *wizard { *AVAILABLE 0 }
                *9320 { *AVAILABLE 0 *ITEMS { *item_potion_health_5 "" } }
                *druid { *AVAILABLE 1 *ITEMS { *item_staff_shield "" } *AVAILABLEITEMS { *staff_fire "" } }
            }
        }
        *newgame_dark { *CAMPAIGN dark { *mission } *CHARACTERS { *assassin { *AVAILABLE 1 *AVAILABLEITEMS { *dagger "" *item_potion_health_5 "" } } } }
        """;

    private const string Rpg = """
        *item_basic { *RPGCLASS melee *ITEMTYPE 0 *PRICE 40 }
        *item_upgrade { *CLASSNAME item_basic *PRICE 90 }
        *item_shield { *RPGCLASS shield *ITEMTYPE 0x101 *PRICE 10 }
        *armour_level1 { *RPGCLASS item *ITEMTYPE 0x200 *PRICE 50 *NUMITEMS 1 }
        *armour_level2 { *CLASSNAME armour_level1 *PRICE 150 *NUMITEMS 2 }
        *bolts_small { *RPGCLASS ammo *ITEMTYPE 0x110 *PRICE 10 *NUMITEMS 10 }
        *bolts_large { *CLASSNAME bolts_small *PRICE 20 *NUMITEMS 20 }
        *dagger { *RPGCLASS melee *ITEMTYPE 0x009 *PRICE 30 }
        *item_potion_health_5 { *RPGCLASS potion *ITEMTYPE 0x106 *PRICE 750 *NUMITEMS 5 }
        *staff_fire { *RPGCLASS stafffire *ITEMTYPE 0x010 *PRICE 100 *SHIELD staff_shield_effect *SHIELD_MANACOST 30 *SHIELD_MANADRAWDELAY 1 *SHIELD_ICONSURFACE gui_icon_shieldfire }
        *item_staff_shield { *RPGCLASS staffsecondary *ITEMTYPE 0x109 *LINKEDITEMTYPES 0x10,0x11,0x16 *FLAGS canblock+needequippedlink *MAXITEMS 300 *NUMITEMS 300 }
        """;

    private const string Characters = """
        *Player_Paladin { *CLASSNAME Character *MODEL knight *RPGOBJECT char { *ATTRIB_HEALTH 350 *ATTRIB_MAXHEALTH 350 } }
        *Player_9320 { *CLASSNAME Character *MODEL robot *RPGOBJECT char }
        *Player_PaladinA1 { *CLASSNAME Player_Paladin *MODEL knightA1 }
        *Player_PaladinA2 { *CLASSNAME Player_Paladin *MODEL knightA2 }
        *Player_Assassin { *CLASSNAME Character *MODEL assassin *RPGOBJECT char }
        *Player_Druid { *CLASSNAME Character *MODEL druid *RPGOBJECT char { *ATTRIB_MANA 300 *ATTRIB_MAXMANA 300 } }
        *staff_shield_effect { *CLASSNAME StaffShield *RADIUS "128,128,128" }
        *Ai_Skeleton_L8 { *CLASSNAME Character *MODEL skeleton *RPGOBJECT char { *ITEM0 item_upgrade *bolts_small *ATTRIB_HEALTH 100 *ATTRIB_MAXHEALTH 100 } }
        *EnclaveDM { *classname P3DM }
        """;

    private static ArenaLoadouts Catalog() => new(new CampaignDefinition(RegistryText.Parse(Campaign)),
        TemplateLibrary.FromNodes(RegistryText.Parse(Characters).Children), TemplateLibrary.FromNodes(RegistryText.Parse(Rpg).Children));

    private static ArenaLoadoutWindow Window(ArenaLoadouts catalog, bool entering = true)
    {
        var window = new ArenaLoadoutWindow(catalog, new TextLocalization([], cp1251: false, language: RemakeStrings.English));
        window.Open(entering);
        Assert.Equal(ArenaLoadoutScreen.Intro, window.Screen);
        window.CompleteVideo(window.Videos[0]);
        Assert.Equal(ArenaLoadoutScreen.Side, window.Screen);
        return window;
    }

    private static void Depart(ArenaLoadoutWindow window)
    {
        Assert.Equal(ArenaLoadoutScreen.Outro, window.Screen);
        window.CompleteVideo(Assert.Single(window.Videos, video => video.Surface == "*VIDEO_Gui_CharBird_02C"));
        Assert.False(window.Visible);
    }

    [Fact]
    public void TheCatalogTakesTheCampaignsHeroesWithEveryItemAndTheBestOfEachAsTheStart()
    {
        var catalog = Catalog();
        // A hero without a template (wizard) or a weapon slot (9320, a potion slot only: owner, 2026-11-30)
        // is left out. The campaign's NPCs are not offered, though the install has Ai_Skeleton_L8 (owner, 2026-12-03).
        Assert.Equal(["paladin", "druid"], catalog.Heroes(ArenaSide.Light).ToArray());
        Assert.Equal(["assassin"], catalog.Heroes(ArenaSide.Dark).ToArray());
        Assert.Equal([ArenaSide.Light, ArenaSide.Dark], Enum.GetValues<ArenaSide>());
        // The first items and all that the campaign could give, locks of the missions ignored.
        Assert.Equal(["item_basic", "item_upgrade", "item_shield", "armour_level1", "armour_level2", "bolts_small", "bolts_large"],
            catalog.Items(ArenaSide.Light, "paladin").Select(item => item.Id));
        // No gold in the arena: the dearest of each type a slot holds, the ammunition of a sub-slot too.
        Assert.Equal(["item_upgrade", "item_shield", "armour_level2", "bolts_large"], catalog.DefaultItems(ArenaSide.Light, "paladin").ToArray());
        Assert.Equal("Player_paladinA2", catalog.Template(new ArenaChoice(ArenaSide.Light, "PALADIN", catalog.DefaultItems(ArenaSide.Light, "paladin"))));
        Assert.Equal("Player_paladin", catalog.Template(new ArenaChoice(ArenaSide.Light, "paladin", [])));
        Assert.Equal("knightA2", catalog.Model("Player_PaladinA2"));
    }

    [Fact]
    public void AHeroKeepsTheFirstItemsNoSlotHoldsAsTheStavesShield()
    {
        var catalog = Catalog();
        // item_staff_shield (0x109) is in every hero's ITEMS and in no slot: the campaign gives it always.
        Assert.Equal(["item_staff_shield"], catalog.FixedItems(ArenaSide.Light, "druid").ToArray());
        Assert.Empty(catalog.FixedItems(ArenaSide.Light, "paladin"));
        Assert.Equal(["item_staff_shield", "staff_fire"], catalog.Grants(new ArenaChoice(ArenaSide.Light, "druid", ["staff_fire"])).ToArray());
        Assert.Equal(["item_staff_shield"], catalog.Grants(new ArenaChoice(ArenaSide.Light, "druid", ["item_staff_shield"])).ToArray());
    }

    [Theory]
    [InlineData(ArenaSide.Light, "paladin", "item_basic,item_upgrade")] // two of one type
    [InlineData(ArenaSide.Light, "paladin", "item_potion_health_5")] // not the hero's
    [InlineData(ArenaSide.Light, "assassin", "")] // a hero of the other side
    [InlineData(ArenaSide.Light, "wizard", "")] // no template
    [InlineData(ArenaSide.Light, "9320", "")] // no weapon
    [InlineData(ArenaSide.Dark, "Ai_Skeleton_L8", "")] // an NPC of the campaign
    public void TheServerRefusesAChoiceTheInstallDoesNotAllow(ArenaSide side, string hero, string items) =>
        Assert.Null(Catalog().Template(new ArenaChoice(side, hero, [.. items.Split(',', StringSplitOptions.RemoveEmptyEntries)])));

    [Fact]
    public void TheCommandNamesItemsByTheirPlaceSoAFullHeroFitsALine()
    {
        var catalog = Catalog();
        var choice = new ArenaChoice(ArenaSide.Light, "paladin", ["item_shield", "bolts_large"]);
        var command = catalog.Command(choice);
        Assert.Equal("loadout light paladin 2 6", command);
        Assert.True(catalog.TryParse(command["loadout ".Length..], out var parsed));
        Assert.Equal(choice.Items.ToArray(), parsed.Items.ToArray());
        Assert.False(catalog.TryParse("light paladin 7", out _));
        Assert.False(catalog.TryParse("light paladin sword", out _));
        Assert.False(catalog.TryParse("grey paladin", out _));
        // The NPC side the window had until 2026-12-03 is no side.
        Assert.False(catalog.TryParse("npc Ai_Skeleton_L8", out _));
        Assert.False(catalog.TryParse("npc:Dark Ai_Skeleton_L8", out _));
        Assert.False(catalog.TryParse("2 Ai_Skeleton_L8", out _));
    }

    [Fact]
    public void TheWindowGoesSideHeroEquipmentAndSendsTheChoiceAfterTheDeparture()
    {
        var window = Window(Catalog());
        // The side is chosen with left and right, as the hero is; up and down do nothing.
        window.Move(1);
        window.Confirm();
        Assert.Equal(ArenaLoadoutScreen.Character, window.Screen);
        Assert.Equal((ArenaSide.Light, "paladin"), (window.Side, window.Hero));
        window.Confirm();
        Assert.Equal(ArenaLoadoutScreen.OpeningEquipment, window.Screen);
        Assert.Null(window.TakeCommand());
        window.CompleteVideo(Assert.Single(window.Videos, video => video.Surface == "*VIDEO_Gui_CharBird_02B"));
        Assert.Equal(ArenaLoadoutScreen.Equipment, window.Screen);

        // Up from «Enter game» is the armour; the left arrow takes it down a level.
        window.Move(-1);
        window.Horizontal(-1);
        Assert.Equal("Player_paladinA1", Catalog().Template(window.Choice));
        // The shield: its list, the empty slot first.
        window.Move(-2);
        window.Confirm();
        Assert.Equal(ArenaLoadoutScreen.Items, window.Screen);
        window.Move(-1);
        window.Confirm();
        Assert.Equal(ArenaLoadoutScreen.Equipment, window.Screen);
        Assert.DoesNotContain("item_shield", window.Choice.Items);
        // The bolts open their group; its back row returns.
        window.Move(1);
        window.Confirm();
        Assert.Equal(ArenaLoadoutScreen.Ammo, window.Screen);
        window.Move(-1);
        window.Confirm();
        Assert.Equal(ArenaLoadoutScreen.Equipment, window.Screen);

        window.Move(2);
        window.Confirm();
        Depart(window);
        Assert.Equal("loadout light paladin 1 3 6", window.TakeCommand());
        Assert.Null(window.TakeCommand());
    }

    // ReviewV10 C-12: a gamepad's cross and A reached the menus and the campaign's screens, not this window.
    [Fact]
    public void AGamepadChoosesTheHero()
    {
        var frontend = new FrontendWindow(RegistryText.Parse("*WINDOW MENU { *CLASSNAME P3Menu }"), new TextLocalization([]));
        var window = Window(Catalog());
        Assert.False(Desktop.DesktopGamePad.Menu(frontend, null, null));
        Assert.True(Desktop.DesktopGamePad.Menu(frontend, null, window));
        window.Close();
        Assert.False(Desktop.DesktopGamePad.Menu(frontend, null, window));
    }

    // ReviewV10 C-2: the list hung from its selected row, so pointing at a row scrolled it, tick after tick.
    [Fact]
    public void PointingAtARowOfALongListDoesNotScrollIt()
    {
        var blades = Enumerable.Range(0, 10).Select(i => "blade" + i).ToArray();
        var campaign = Campaign.Replace("*dagger \"\"", string.Join(' ', blades.Select(blade => $"*{blade} \"\"")), StringComparison.Ordinal);
        var rpg = Rpg + string.Concat(blades.Select(blade => $"\n*{blade} {{ *RPGCLASS melee *ITEMTYPE 0x009 *PRICE 30 }}"));
        var window = Window(new ArenaLoadouts(new CampaignDefinition(RegistryText.Parse(campaign)),
            TemplateLibrary.FromNodes(RegistryText.Parse(Characters).Children), TemplateLibrary.FromNodes(RegistryText.Parse(rpg).Children)));
        window.Horizontal(1); window.Confirm(); window.Confirm();
        window.CompleteVideo(Assert.Single(window.Videos, video => video.Surface == "*VIDEO_Gui_CharBird_02B"));
        window.Move(1); window.Confirm();
        Assert.Equal(ArenaLoadoutScreen.Items, window.Screen);
        while (Shown().Last() != "blade9") { window.Move(1); }
        string[] end = ["blade3", "blade4", "blade5", "blade6", "blade7", "blade8", "blade9"];
        Assert.Equal(end, Shown());
        for (var i = 0; i < 4; i++) { window.Hover(new Vector2(100, 65 + 25)); Assert.Equal(end, Shown()); }
        window.Confirm();
        Assert.Contains("blade4", window.Choice.Items);

        string[] Shown()
        {
            var overlay = new Overlay(); window.Render(overlay, 0);
            return [.. overlay.Labels.Where(label => label.StartsWith("ITEMNAME_BLADE", StringComparison.Ordinal)).Select(label => label["ITEMNAME_".Length..].ToLowerInvariant())];
        }
    }

    [Fact]
    public void TheWindowOffersOnlyTheTwoCampaignsSides()
    {
        // Light and Dark, no NPC (owner, 2026-12-03): left from the first is the last, two steps return.
        var window = Window(Catalog());
        window.Horizontal(2);
        window.Confirm();
        Assert.Equal(ArenaSide.Light, window.Side);
        window.Back();
        window.Horizontal(-1);
        window.Confirm();
        Assert.Equal((ArenaSide.Dark, "assassin"), (window.Side, window.Hero));
        var overlay = new Overlay();
        window.Back();
        window.Render(overlay, 0);
        Assert.DoesNotContain(overlay.Labels, label => label.Contains("NPC", StringComparison.Ordinal));
    }

    [Fact]
    public void EscapeGoesBackAndOnlyTheWindowOpenedFromThePauseClosesOnTheFirstScreen()
    {
        var entering = Window(Catalog());
        entering.Confirm();
        Assert.True(entering.Back());
        Assert.Equal(ArenaLoadoutScreen.Side, entering.Screen);
        Assert.False(entering.Back());
        Assert.True(entering.Visible);

        var again = Window(Catalog(), entering: false);
        Assert.True(again.Back());
        Assert.False(again.Visible);
        Assert.Null(again.TakeCommand());
    }

    [Fact]
    public void TheMouseChoosesTheSideByItsArrowsAndTheNameAndDrawsThePlate()
    {
        var window = Window(Catalog());
        Click(window, new Vector2(270, 270));
        var overlay = new Overlay();
        window.Render(overlay, 0);
        Assert.Contains(overlay.Labels, label => label.Contains("assassin", StringComparison.OrdinalIgnoreCase));
        Click(window, new Vector2(160, 275));
        Assert.Equal((ArenaLoadoutScreen.Character, ArenaSide.Dark), (window.Screen, window.Side));
        window.Render(overlay, 0);
        Assert.Contains("assassin", overlay.Models);

        static void Click(ArenaLoadoutWindow window, Vector2 point)
        {
            window.Pointer(point, down: true);
            window.Pointer(point, down: false);
        }
    }

    [Fact]
    public void TheHeroDescriptionStartsWithItsHealth()
    {
        var window = Window(Catalog());
        window.Confirm();
        var overlay = new Overlay();
        window.Render(overlay, 0);
        Assert.Contains(overlay.Labels, label => label.StartsWith("Health: 350\n", StringComparison.Ordinal));
    }

    // ---- The server ----

    private static (Harness Harness, GameObject Game, DirectoryInfo Install) Start(string mode, params (string Name, bool Window)[] players)
    {
        var install = Directory.CreateTempSubdirectory("arena-");
        Directory.CreateDirectory(Path.Combine(install.FullName, "Registry"));
        File.WriteAllText(Path.Combine(install.FullName, "Registry", "Campaign.xrg"), Campaign);
        var templates = TemplateLibrary.FromNodes(RegistryText.Parse(Characters).Children);
        var own = mode == "DM" ? "*gameclass EnclaveDM" : "*gameclass P3TeamDM\n*fixedteams 1\n*numfixedteams 2";
        var game = GameModes.Make(templates, mode, RegistryText.Parse("*enterwindow selectclass\n*enterspectator 1\n*enterintermission 1\n*roundcountdown 0"), RegistryText.Parse(own));
        var files = new ResourceManager(install.FullName, templates, TemplateLibrary.FromNodes(RegistryText.Parse(Rpg).Children));
        files.AddWorld("Arena", TestBsp.RoomWorld([[("CLASSNAME", "WorldSpawn")],
            [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "-60,0,0"), ("TEAM", "0")], [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "60,0,0"), ("TEAM", "1")],
            [("CLASSNAME", "Info_Intermission"), ("ORIGIN", "0,0,150")]]));
        var harness = new Harness(0, files: files, level: [], world: "Initial", serverOptions: game.Options());
        harness.World.ChangeWorld("Arena");
        foreach (var (name, window) in players)
        {
            List<KeyValuePair<string, string>> variables = [new("NAME", name)];
            if (window) { variables.Add(new(ArenaLoadouts.WindowVariable, "1")); }
            harness.Connect(name, new ClientSessionOptions { Variables = variables, Build = "tests" });
        }
        harness.Load();
        harness.Frame(2);
        return (harness, Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]), install);
    }

    private static IReadOnlyList<string> Items(Harness harness, GameObject game, int client) =>
        [.. Assert.IsType<CharacterObject>(harness.World[game.Records[client].Object]).Rpg.Inventories.SelectMany(i => i.Items).Select(i => i.Name)];

    [Fact]
    public void AClientWithTheWindowWaitsInTheOverviewAndEntersWithItsChoice()
    {
        var (harness, game, install) = Start("DM", ("Ann", true), ("Bob", false));
        using var _ = harness;
        try
        {
            // Bob's client has no window: he enters at once as before (decisions.md 42).
            Assert.Equal(MatchFlags.None, game.Records[1].Flags & MatchFlags.Overview);
            Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
            Assert.Equal(MatchFlags.Overview, game.Records[0].Flags & MatchFlags.Overview);
            Assert.Equal(ArenaLoadouts.Window, harness.Clients[0].World.Registry.Get(ClientRegistry.Main, "WINDOW"));

            harness.Clients[0].GameCommand("loadout light paladin 2 4");
            harness.Frame(4);
            Assert.Equal(MatchFlags.None, game.Records[0].Flags & (MatchFlags.Overview | MatchFlags.Spectator));
            Assert.Equal("", harness.Clients[0].World.Registry.Get(ClientRegistry.Main, "WINDOW"));
            Assert.Equal("Player_paladinA2", game.Records[0].Character);
            // The template's own items go; the chosen ones come.
            Assert.Equal(["item_shield", "armour_level2"], Items(harness, game, 0).Where(name => name != "unarmed").Order(StringComparer.Ordinal).Reverse());

            // A later 0x14 (a new name) keeps the choice.
            harness.Clients[0].SendVariables([new("NAME", "Anna"), new(ArenaLoadouts.WindowVariable, "1")]);
            harness.Frame(4);
            Assert.Equal("Player_paladinA2", game.Records[0].Character);
        }
        finally { install.Delete(recursive: true); }
    }

    [Fact]
    public void AMageOfTheArenaHoldsTheStavesShieldOnTheSecondButton()
    {
        var (harness, game, install) = Start("DM", ("Ann", true));
        using var _ = harness;
        try
        {
            harness.Clients[0].GameCommand("loadout light druid 1");
            harness.Frame(30);
            var mage = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
            Assert.Equal("staff_fire", mage.Rpg.Inventories[0].Equipped?.Name);
            // The campaign's ITEMS give it; the window has no slot for it.
            Assert.Equal("item_staff_shield", mage.Rpg.Inventories[1].Equipped?.Name);

            // The right button raises the staff's magic shield and pays its mana.
            mage.State.Buttons = ControlButtons.Attack2;
            harness.Frame();
            Assert.Single(harness.World.Objects.OfType<StaffShieldObject>());
            Assert.Equal(270, mage.Rpg.Attribute("mana").Current);
            // The HUD keeps the mana bar the shield drains (GC:100BE960): no SHIELD_ICONSURFACE over it.
            Assert.Equal((byte)0, mage.State.HudMode);
            Assert.Equal(0, HudData.Surface(mage.State.HudSurface));
        }
        finally { install.Delete(recursive: true); }
    }

    // ReviewV10 H-6: the press of the first button forgot that the held second one had used a key.
    [Fact]
    public void AShotWhileTheSecondButtonHoldsAUsedKeyRaisesNoShield()
    {
        var (harness, game, install) = Start("DM", ("Ann", true));
        using var _ = harness;
        try
        {
            harness.Clients[0].GameCommand("loadout light druid 1");
            harness.Frame(30);
            var mage = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
            mage.Rpg.GiveItem((RpgItem)new RpgFactory(TemplateLibrary.FromNodes([
                TestWorld.Node("use_generic", ("RPGCLASS", "pickup"), ("ITEMTYPE", "0x10e"), ("DONTDESTROY", "1")),
                TestWorld.Node("item_key_test", ("RPGCLASS", "pickup"), ("ITEMTYPE", "0x101")),
            ])).Create("item_key_test")!);
            Assert.Equal(1, harness.World.Send(mage.Index, new ObjectMessage(GameMessages.UseHint, Sender: mage.Index, Data: "item_key_test")));
            mage.State.Buttons = ControlButtons.Attack2;
            harness.Frame();
            Assert.DoesNotContain(mage.Rpg.Inventories[1].Items, item => item.Name.Equals("item_key_test", StringComparison.OrdinalIgnoreCase));
            mage.State.Buttons = ControlButtons.Attack | ControlButtons.Attack2;
            harness.Frame(40);
            Assert.Empty(harness.World.Objects.OfType<StaffShieldObject>());
        }
        finally { install.Delete(recursive: true); }
    }

    [Fact]
    public void AMagesShieldOfTheArenaTurnsAnotherPlayersBlow()
    {
        var (harness, game, install) = Start("DM", ("Ann", true), ("Bob", false));
        using var _ = harness;
        try
        {
            harness.Clients[0].GameCommand("loadout light druid 1");
            harness.Frame(30);
            var mage = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
            var enemy = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
            mage.State.Buttons = ControlButtons.Attack2;
            harness.Frame();
            Assert.Single(harness.World.Objects.OfType<StaffShieldObject>());
            var health = mage.Rpg.Attribute("health").Current;
            var amount = harness.World.Send(mage.Index, new ObjectMessage(GameMessages.Damage, Sender: enemy.Index,
                Data: new DamageInfo(50, DamageType.Blockable) { Point = harness.World.WorldMatrix(mage.Index).Translation }));
            Assert.Equal(0, amount);
            Assert.Equal(health, mage.Rpg.Attribute("health").Current);
        }
        finally { install.Delete(recursive: true); }
    }

    [Fact]
    public void InTeamDeathmatchTheSideIsTheTeamAndAnNpcIsRefused()
    {
        var (harness, game, install) = Start("TeamDM", ("Ann", false));
        using var _ = harness;
        try
        {
            var body = game.Records[0].Object;
            harness.Clients[0].GameCommand("loadout dark assassin 0");
            harness.Frame(4);
            // The team changes at once (TeamDM's change of team respawns), the character with it.
            Assert.Equal("Dark", game.Records[0].Team);
            Assert.NotEqual(body, game.Records[0].Object);
            Assert.Equal("Player_assassin", game.Records[0].Character);
            Assert.Contains("dagger", Items(harness, game, 0));

            // A refused choice changes nothing: a bad item, and an NPC (owner, 2026-12-03).
            harness.Clients[0].GameCommand("loadout light paladin 99");
            harness.Clients[0].GameCommand("loadout npc:Light Ai_Skeleton_L8");
            harness.Frame(4);
            Assert.Equal((ArenaSide.Dark, "Dark", "Player_assassin"), (game.Records[0].Loadout!.Side, game.Records[0].Team, game.Records[0].Character));
        }
        finally { install.Delete(recursive: true); }
    }

    // X-2: every change of the side is a line for all and a new body, and the game commands' own credit
    // let forty of them through at once.
    [Fact]
    public void AFloodOfSideChangesIsCutAsChatIs()
    {
        var (harness, game, install) = Start("TeamDM", ("Ann", false), ("Bob", false));
        using var _ = harness;
        try
        {
            var heard = new List<string>();
            harness.Clients[0].ConsoleOutput = heard.Add;
            var told = new List<string>();
            harness.Clients[1].ConsoleOutput = told.Add;
            int Changes() => heard.Count(line => line.StartsWith("Bob changed team", StringComparison.Ordinal) || line.StartsWith("Bob joined team", StringComparison.Ordinal));
            var dark = false;
            void Flood(int count)
            {
                for (var i = 0; i < count; i++) { harness.Clients[1].GameCommand((dark = !dark) ? "loadout dark assassin" : "loadout light paladin"); }
                for (var i = 0; i < 4; i++) { harness.Frame(0); }
            }

            // Both sides in turn, so each one taken is a change.
            harness.Clients[1].GameCommand("loadout light paladin"); harness.Frame(0); harness.Frame(0);
            Assert.Equal("Light", game.Records[1].Team);
            harness.Frame(ClientRules.TextTicks * ClientRules.TextBurst);
            heard.Clear();
            Flood(30);
            Assert.InRange(Changes(), 1, ClientRules.TextBurst);
            Assert.Single(told, line => line.StartsWith("Too many messages", StringComparison.Ordinal));

            // The credit comes back with the time.
            harness.Frame(ClientRules.TextTicks * ClientRules.TextBurst);
            heard.Clear();
            var other = game.Records[1].Team == "Light" ? "dark assassin" : "light paladin";
            harness.Clients[1].GameCommand("loadout " + other); harness.Frame(0); harness.Frame(0);
            Assert.Equal(1, Changes());
        }
        finally { install.Delete(recursive: true); }
    }

    [Fact]
    public void InDeathmatchAChoiceInPlayWaitsForTheNextRespawn()
    {
        var (harness, game, install) = Start("DM", ("Ann", false));
        using var _ = harness;
        try
        {
            var body = game.Records[0].Object;
            harness.Clients[0].GameCommand("loadout dark assassin 0 1");
            harness.Frame(4);
            Assert.Equal(body, game.Records[0].Object);
            Assert.Equal("Player_assassin", game.Records[0].Character);

            Assert.IsType<CharacterObject>(harness.World[body]).Die(-1, DamageType.None);
            var dead = Assert.IsType<CharacterObject>(harness.World[body]);
            harness.World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.RespawnRequest, dead.PlayerNumber, 0, body));
            harness.Frame(4);
            Assert.NotEqual(body, game.Records[0].Object);
            Assert.Contains("item_potion_health_5", Items(harness, game, 0));
        }
        finally { install.Delete(recursive: true); }
    }

    private sealed class Overlay : IOverlaySink
    {
        public List<string> Labels { get; } = [];
        public List<string> Models { get; } = [];
        public float HudScale => 1;
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 rectangle, float time) => Models.Add(name);
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) => Labels.Add(text);
    }
}
