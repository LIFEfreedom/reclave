using System.Numerics;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int CheckAiWeaponLifecycleVector(string name, JsonElement input, JsonElement output, string label)
    {
        if (name == "weapon_switch")
        {
            int[] approved = [1, 1, 1, -1, 1, 1, 1, -1, 0, 2, 0, -1, 0, 1, -1, -1];
            var handlers = input.GetProperty("handlers").EnumerateArray().ToArray();
            var usable = input.GetProperty("usable").EnumerateArray().Select(AiInt).ToArray();
            var candidates = handlers.Select((h, i) => (AiInt(h.GetProperty("class_id")), usable[i] != 0,
                AiWeaponRules.InitialScore(AiInt(h.GetProperty("class_id"))))).ToArray();
            var mode = AiInt(input.GetProperty("mode"));
            var selected = AiWeaponRules.SelectIndex(candidates, handlers.Length > 0 ? 0 : -1, mode);
            // Зафиксированные результаты развилки 1а, отдельно от оригинального выбора min(ITEMTYPE).
            var caseIndex = mode < 3 && handlers.Length == 3 ? mode * 4 + (usable.All(v => v == 0) ? 3 : usable[0] == 0 ? 1 : usable[2] == 0 ? 2 : 0)
                : handlers.Length == 2 ? (mode == 2 ? 12 : 13) : handlers.Length == 1 ? 14 : 15;
            Require(selected == approved[caseIndex], label + "/approved rating selection");
            var original = output.GetProperty("equipped_idx").EnumerateArray().Select(AiInt).DefaultIfEmpty(-1).Single();
            return selected == original ? 0 : 1;
        }
        if (name == "spawn_index")
        {
            var types = input.GetProperty("inventory_types").EnumerateArray().Select(AiInt).ToArray(); var index = AiInt(input.GetProperty("index"));
            Require((index >= 0 && index < types.Length ? types[index] : -1) == AiInt(output.GetProperty("item_type_or_neg1")), label + "/legacy consumer contract");
            return 0;
        }
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes); var templates = TemplateLibrary.FromNodes([]);
        var world = new ServerWorld(classes, new ResourceManager("", templates, templates), new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("AiWeaponVector", []); var node = new RegistryNode("npc", ""); node.SetValue("CLASSNAME", "Character");
        var npc = (CharacterObject)world[world.Create(node)]!;
        int[] itemTypes = [5, 20, 2]; string[] aiTypes = ["MELEE_SWORD", "RANGED_CROSSBOW", "MELEE_DAGGER"];
        var factory = new Reclave.Game.Server.Rpg.RpgFactory(templates);
        void Give(int i)
        {
            var item = new RegistryNode("item" + i, "melee"); item.SetValue("ITEMTYPE", itemTypes[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
            item.SetValue("AI_TYPE", aiTypes[i]); npc.Rpg.GiveItem((Reclave.Game.Server.Rpg.RpgItem)factory.Create(item)!);
        }
        for (var i = 0; i < 3; i++) { Give(i); }
        npc.Rpg.Attribute("wait").Current = 0;
        var before = AiInt(input.GetProperty("current_before")); var inventory = npc.Rpg.Inventories[0];
        if (before < 3) { inventory.Select(itemTypes[before], npc.Rpg); npc.Rpg.Tick(); }
        npc.Brain.RefreshWeapons(); var old = npc.Brain.Weapon;
        if (AiBool(input, "dirty")) { for (var i = 0; i < 3; i++) { Give(i); } }
        var equipped = AiInt(input.GetProperty("equipped_idx"));
        if (equipped >= 0) { inventory.Select(itemTypes[equipped], npc.Rpg); npc.Rpg.Tick(); }
        else if (inventory.Equipped is { } item) { npc.Rpg.RemoveItem(item); }
        npc.Brain.RefreshWeapons();
        Require(equipped < 0 ? npc.Brain.Weapon is null : npc.Brain.Weapon?.Item.ItemType == itemTypes[equipped], label + $"/actual RPG identity: equipped={equipped}, handler={npc.Brain.Weapon?.Item.ItemType}, selected={inventory.Selected?.ItemType}, rpg={inventory.Equipped?.ItemType}, wait={npc.Rpg.Attribute("wait").Current}");
        if (old is not null && old != npc.Brain.Weapon) { Require(old.Target == ObjectReference.None && old.AttackCounter == -1, label + "/old state released"); }
        return equipped == AiInt(output.GetProperty("current_after")) ? 0 : 1;
    }
    private static void CheckAiScriptOrderVector(JsonElement input, JsonElement output, string label)
    {
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        var templates = TemplateLibrary.FromNodes([]);
        var world = new ServerWorld(classes, new ResourceManager("", templates, templates), new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("AiVector", []);
        CharacterObject Create(string name, float x)
        {
            var node = new RegistryNode(name, ""); node.SetValue("CLASSNAME", "Character"); node.SetValue("TARGETNAME", name);
            node.SetValue("ORIGIN", $"{x},0,80"); node.SetValue("PHYS_NOGRAVITY", "1");
            return (CharacterObject)world[world.Create(node)]!;
        }
        var npc = Create("owner", 0); var target = Create("target", 200);
        var impulse = AiInt(input.GetProperty("impulse"));
        var text = impulse is 20 or 21 ? "1,2,3" : impulse is >= 29 and <= 36 ? "target" : "7";
        for (var i = 0; i < AiInt(input.GetProperty("repeat")); i++)
        { world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, impulse, target.Index, target.Index, Data: text)); }
        Require(npc.Brain.ScriptOrders.SequenceEqual(output.GetProperty("orders").EnumerateArray().Select(AiInt).ToArray()), label + "/six slots");
        if (impulse == 22)
        {
            // Эталон 100AD750 проверяет переключение устройства, а не AddOrder(3).
            var crouch = AiInt(output.GetProperty("crouch")) != 0;
            Require(!npc.Brain.ScriptBusy, label + "/stance does not block behaviour");
            for (var tick = 0; tick < 3; tick++)
            {
                npc.Brain.Devices.BeginTick();
                var frame = npc.Brain.Devices.BuildFrame();
                var buttons = frame.Records.Single(r => r.Type == ControlType.Buttons);
                Require((((ControlButtons)buttons.UInt32(0) & ControlButtons.Crouch) != 0) == crouch, label + "/stance latch");
            }
        }
    }
}
