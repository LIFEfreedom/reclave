using System.Runtime.InteropServices;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class PotionTests
{
    [Theory]
    [InlineData(1, false, true)] [InlineData(3, false, true)]
    [InlineData(1, true, true)] [InlineData(3, true, true)]
    [InlineData(1, false, false)] [InlineData(3, false, false)]
    [InlineData(1, true, false)] [InlineData(3, true, false)]
    public void DrinkingShowsTheBottleInHandThenRestoresThePreviousItem(int quantity, bool equipped, bool hasShield)
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("item_shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"), ("MODEL", @"weapons\shield")),
            TestWorld.Node("item_potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"), ("FLAGS", "forceselected"),
                ("MODEL", @"world\potion"), ("NUMITEMS", quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("POTION_HEALTH", "20")),
        ]));
        var shield = Assert.IsType<RpgShield>(factory.Create("item_shield_test"));
        var potion = Assert.IsType<RpgPotion>(factory.Create("item_potion_test"));
        if (hasShield) actor.Rpg.GiveItem(shield);
        actor.Rpg.GiveItem(potion);
        if (equipped || hasShield)
        { Assert.True(actor.Rpg.Select(1, equipped ? potion.ItemType : shield.ItemType, forced: true)); }
        for (var tick = 0; tick < 12; tick++) play.Frame();
        actor.Rpg.Attribute("maxhealth").Current = 100;
        actor.Rpg.Attribute("health").Current = 50;
        if (equipped) play.Input.Press(ControlButtons.Attack2);
        else Assert.True(play.Input.ActivateItem(play.Time.Now, "0x106"));
        // Питьё: щит убирается, бутылка появляется в руке на время питья и убирается,
        // прежний предмет второй руки возвращается.
        var bottle = play.Server.Resources.Model(@"world\potion");
        var sawBottle = false;
        for (var tick = 0; tick < 3; tick++) { play.Frame(); sawBottle |= actor.State.ShieldModel == bottle; }
        play.Input.Release(ControlButtons.Attack2);
        for (var tick = 0; tick < 40; tick++)
        {
            play.Frame();
            sawBottle |= actor.State.ShieldModel == bottle;
        }

        Assert.True(sawBottle, "бутылка не появилась в руке во время питья");
        Assert.NotEqual(bottle, actor.State.ShieldModel);
        Assert.Equal(70, actor.State.Health);
        Assert.Equal(quantity - 1, potion.NumItems);
        Assert.Equal(quantity > 1, actor.Rpg.Inventories[1].Items.Contains(potion));
        Assert.Same(hasShield ? shield : null, actor.Rpg.Inventories[1].Equipped);
        Assert.Same(hasShield ? shield : null, actor.Rpg.Inventories[1].Selected);
        var copy = MemoryMarshal.Read<CharacterState>(play.Client[actor.Index]!.State);
        Assert.Equal(actor.State.ShieldModel, copy.ShieldModel);
        Assert.Equal(hasShield ? play.Server.Resources.Model(@"weapons\shield") : 0, copy.ShieldModel);
    }
}
