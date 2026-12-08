using Reclave.Formats.Registry;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

// ReviewV2 #137: замена предмета того же ITEMTYPE перенаправляет Selected и _pending,
// как Equipped; иначе SelectRelative стартует с IndexOf(stale) = -1 и встаёт перезарядка.
public sealed class ItemReplaceTests
{
    [Fact]
    public void ReplacingEquippedSelectedItemRedirectsSelection()
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("bow_old", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x100")),
            TestWorld.Node("bow_new", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x100")),
            TestWorld.Node("bow_spare", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x101")),
        ]));
        var owner = new RpgChar("test");
        owner.Read([], factory);
        var old = Assert.IsType<RpgWeapon>(factory.Create("bow_old"));
        var spare = Assert.IsType<RpgWeapon>(factory.Create("bow_spare"));
        Assert.True(owner.GiveItem(old).Accepted);
        Assert.True(owner.GiveItem(spare).Accepted);
        Assert.True(owner.Inventories[1].Select(0x100, owner));
        Assert.True(owner.Inventories[1].Switch());
        Assert.Same(old, owner.Inventories[1].Equipped);

        var fresh = Assert.IsType<RpgWeapon>(factory.Create("bow_new"));
        var replaced = owner.GiveItem(fresh);
        Assert.True(replaced.Accepted);
        Assert.Same(old, replaced.Replaced);
        Assert.Same(fresh, owner.Inventories[1].Equipped);
        Assert.Same(fresh, owner.Inventories[1].Selected);
        // _pending пуст (Switch выше его израсходовал): выбирать нечего, Switch честно сообщает об этом.
        Assert.False(owner.Inventories[1].Switch());

        // Относительный выбор идёт от нового предмета, а не с IndexOf(stale) = -1.
        Assert.True(owner.SelectRelative(1, 1));
        Assert.Same(spare, owner.Inventories[1].Selected);
    }

    // ReviewV3 G-8: Select выполнен, Switch ещё нет; замена перенаправляет и _pending,
    // поэтому отложенная смена экипирует новый предмет, а не удалённый.
    [Fact]
    public void ReplacingSelectedItemBeforeSwitchEquipsTheReplacement()
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("bow_old", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x100")),
            TestWorld.Node("bow_new", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x100")),
            TestWorld.Node("bow_spare", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x101")),
        ]));
        var owner = new RpgChar("test");
        owner.Read([], factory);
        var old = Assert.IsType<RpgWeapon>(factory.Create("bow_old"));
        var spare = Assert.IsType<RpgWeapon>(factory.Create("bow_spare"));
        Assert.True(owner.GiveItem(old).Accepted);
        Assert.True(owner.GiveItem(spare).Accepted);

        Assert.True(owner.Inventories[1].Select(0x101, owner));
        Assert.True(owner.Inventories[1].Switch());
        Assert.Same(spare, owner.Inventories[1].Equipped);
        Assert.True(owner.Inventories[1].Select(0x100, owner));

        var fresh = Assert.IsType<RpgWeapon>(factory.Create("bow_new"));
        var replaced = owner.GiveItem(fresh);
        Assert.True(replaced.Accepted);
        Assert.Same(old, replaced.Replaced);
        Assert.Same(fresh, owner.Inventories[1].Selected);

        Assert.True(owner.Inventories[1].Switch());
        Assert.Same(fresh, owner.Inventories[1].Equipped);
    }
}
