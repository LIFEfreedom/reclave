using Reclave.Formats.Registry;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class RpgTests
{
    [Theory]
    [InlineData("StaffFire")]
    [InlineData("StaffSummon")]
    public void StaffLightFadesWithDarknessAndOrdinaryItemsStayFullyLit(string kind)
    {
        var request = TestWorld.Node("RPGOBJECT", ("MAGICLIGHT_FADEDURATION", "2"));
        request.Value = kind;
        var staff = Assert.IsType<RpgWeapon>(Factory().Create(request));
        Assert.Equal(0, staff.Light);
        for (var i = 0; i < 20; i++) { staff.TickLight(true); }
        Assert.InRange(staff.Light, (byte)126, (byte)128);
        for (var i = 0; i < 21; i++) { staff.TickLight(true); }
        Assert.Equal(255, staff.Light);
        for (var i = 0; i < 41; i++) { staff.TickLight(false); }
        Assert.Equal(0, staff.Light);
        Assert.Equal(255, new RpgItem("sword", "item").Light);
    }

    [Fact]
    public void TemplateOverridesAndAmmoMergeRespectTheMaximum()
    {
        var factory = Factory();
        var request = TestWorld.Node("RPGOBJECT", ("NUMITEMS", "250"));
        request.Value = "bolts";
        var first = Assert.IsType<RpgAmmo>(factory.Create(request));
        var second = Assert.IsType<RpgAmmo>(factory.Create("bolts"));
        Assert.Equal(250, first.NumItems);
        Assert.Equal(200, second.NumItems);

        var character = Assert.IsType<RpgChar>(factory.Create("char"));
        Assert.True(character.GiveItem(first).Accepted);
        Assert.True(character.GiveItem(second).Accepted);
        Assert.Equal(300, Assert.IsType<RpgAmmo>(Assert.Single(character.Inventories[1].Items, item => item.ItemType == 0x110)).NumItems);
    }

    [Fact]
    public void ReplacementReturnsTheOldItemAndLinkedSelectionNeedsItsWeapon()
    {
        var factory = Factory();
        var character = Assert.IsType<RpgChar>(factory.Create("char"));
        var first = Assert.IsType<RpgItem>(factory.Create("sword_a"));
        var second = Assert.IsType<RpgItem>(factory.Create("sword_b"));
        Assert.Null(character.GiveItem(first).Replaced);
        Assert.Same(first, character.GiveItem(second).Replaced);

        var shield = Assert.IsType<RpgShield>(factory.Create("linked_shield"));
        character.GiveItem(shield);
        Assert.False(character.Inventories[1].Select(0x101, character));
        Assert.True(character.Inventories[0].Select(0, character));
        character.Attribute("wait").Current = 0;
        character.Tick();
        Assert.True(character.Inventories[1].Select(0x101, character));
    }

    [Fact]
    public void CharacterTicksWaitPainAndManaRegeneration()
    {
        var factory = Factory();
        var node = TestWorld.Node("RPGOBJECT",
            ("ATTRIB_MANA", "0"), ("ATTRIB_MAXMANA", "10"), ("ATTRIB_PAIN", "8"), ("ATTRIB_WAIT", "2"),
            ("MANAREG_DELAY", "0"), ("MANAREG_RATE", "0.1"), ("MANAREG_AMOUNT", "3"));
        node.Value = "char";
        var character = Assert.IsType<RpgChar>(factory.Create(node));

        character.Tick();
        Assert.Equal(0, character.Attribute("mana").Current);
        Assert.Equal(5, character.Attribute("pain").Current);
        Assert.Equal(1, character.Attribute("wait").Current);
        character.Tick();
        Assert.Equal(0, character.Attribute("mana").Current);
        Assert.Equal(2, character.Attribute("pain").Current);
        Assert.Equal(0, character.Attribute("wait").Current);
        character.Tick();
        Assert.Equal(3, character.Attribute("mana").Current);
    }

    [Fact]
    public void MissingClassesFailButScutumNamesAreRepaired()
    {
        var factory = Factory();
        Assert.Null(factory.Create("enchantment_test"));
        Assert.IsType<RpgShield>(factory.Create("item_shield_scutum_b"));
        Assert.Equal(["enchantment_test"], factory.Failures);
    }

    [Theory]
    [InlineData("item_shield_scutum_b", "item_shield_ancient", "shield", 0x101)]
    [InlineData("item_shield_scutum_r", "item_shield_ancient2", "shield", 0x101)]
    [InlineData("weapon_hammer_heavymoringstar", "weapon_hammer_heavymorningstar", "melee", 0x20)]
    public void OriginalMisspelledItemsReachTheCharacterInventory(string original, string corrected, string kind, int type)
    {
        var template = TestWorld.Node(corrected, ("RPGCLASS", kind), ("ITEMTYPE", type.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var use = TestWorld.Node("use_generic", ("RPGCLASS", "item"), ("ITEMTYPE", "0x10e"));
        var factory = new RpgFactory(TemplateLibrary.FromNodes([template, use]));
        var node = TestWorld.Node("RPGOBJECT", (original, ""));
        node.Value = "char";
        var character = Assert.IsType<RpgChar>(factory.Create(node));
        var item = Assert.IsAssignableFrom<RpgItem>(character.FindItem(type));
        Assert.Equal(original, item.Name);
        Assert.Equal(kind, item.ClassName, ignoreCase: true);
        Assert.Empty(factory.Failures);
    }

    [Fact]
    public void EquippedItemActivatesOnceAndDeactivatesOnRelease()
    {
        var factory = Factory();
        var character = Assert.IsType<RpgChar>(factory.Create("char"));
        var weapon = Assert.IsType<RpgItem>(factory.Create("sword_a"));
        character.GiveItem(weapon);
        Assert.True(character.Select(0, weapon.ItemType));
        character.Attribute("wait").Current = 0;
        Assert.True(character.Tick());

        Assert.True(character.ActivateEquipped(0));
        Assert.True(weapon.Flags.HasFlag(RpgItemFlags.Activated));
        Assert.False(character.ActivateEquipped(0));
        character.DeactivateEquipped(0);
        Assert.False(weapon.Flags.HasFlag(RpgItemFlags.Activated));
    }

    private static RpgFactory Factory()
    {
        var item = TestWorld.Node("item_base", ("RPGCLASS", "item"));
        var ammo = TestWorld.Node("ammo_base", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x110"), ("MAXITEMS", "300"));
        var bolts = TestWorld.Node("bolts", ("classname", "ammo_base"), ("NUMITEMS", "200"));
        var generic = TestWorld.Node("use_generic", ("classname", "item_base"), ("ITEMTYPE", "0x10e"));
        var swordA = TestWorld.Node("sword_a", ("classname", "item_base"), ("ITEMTYPE", "0"));
        var swordB = TestWorld.Node("sword_b", ("classname", "item_base"), ("ITEMTYPE", "0"));
        var shield = TestWorld.Node("linked_shield", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"),
            ("FLAGS", "needequippedlink"), ("LINKEDITEMTYPES", "0"));
        var ancient = TestWorld.Node("item_shield_ancient", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"));
        var ancient2 = TestWorld.Node("item_shield_ancient2", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"));
        var enchantment = TestWorld.Node("enchantment_test", ("RPGCLASS", "enchantment"));
        return new RpgFactory(TemplateLibrary.FromNodes([item, ammo, bolts, generic, swordA, swordB, shield, ancient, ancient2, enchantment]));
    }
}
