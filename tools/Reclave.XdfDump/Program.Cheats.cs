using System.Numerics;
using System.Text.Json.Nodes;
using Reclave.Engine;
using Reclave.Game.Client;
using Reclave.Formats.Registry;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int CheatMenuCheck(string directory, string output)
    {
        var files = new ResourceManager(directory);
        var windows = RegistryText.Load(files.FindFile(@"Gui\P3Wnd.xrg")!);
        var localization = TextLocalization.Load(files);
        var menu = windows.FindAll("WINDOW").Single(w => w.Value == "CHEATMENU");
        var buttons = menu.FindAll("WINDOW").Where(w => w.GetValue("CLASSNAME") == "P3Button").ToArray();
        Require(buttons.Length == 2, "Активных кнопок CHEATMENU должно быть две.");
        var cases = new JsonArray();
        foreach (var sequence in new[] { "ihavethepower", "ihavethepowe", "ihavethepowex", "iihavethepower", "ihavethepowexihavethepower" })
        {
            var window = new FrontendWindow(windows, localization); window.OpenPause(campaign: true, phase: 2, worldReady: true);
            foreach (var key in sequence) { window.ScanKey(key); }
            var expected = sequence is "ihavethepower" or "ihavethepowexihavethepower" ? "CHEATMENU" : "GAMEMENU_CAMPAIGN";
            Require(window.Name == expected && window.CapturesInput && !window.MenuMusic, "Секрет: " + sequence);
            cases.Add((JsonNode)new JsonObject { ["Sequence"] = sequence, ["Window"] = window.Name });
        }
        var actions = new JsonArray();
        foreach (var (y, expected) in new[] { (310, new FrontendAction("giveall")), (340, new FrontendAction("endchallenge", "1")) })
        {
            var window = new FrontendWindow(windows, localization); window.OpenPause(campaign: true, phase: 2, worldReady: true);
            foreach (var key in "ihavethepower") { window.ScanKey(key); }
            var point = new Vector2(300,y); window.Pointer(point,true);
            var action = window.Pointer(point,false);
            Require(action == expected && !window.CapturesInput, "Кнопка: " + expected.Command);
            window.OpenPause(campaign: true, phase: 2, worldReady: true); foreach (var key in "ihavethepower") { window.ScanKey(key); }
            window.Cancel(); Require(window.Name == "GAMEMENU_CAMPAIGN" && window.CapturesInput, "Возврат из CHEATMENU.");
            window.Cancel(); Require(!window.CapturesInput, "Возврат в игру.");
            actions.Add((JsonNode)new JsonObject { ["Script"] = buttons[actions.Count].GetValue("SCRIPT_PRESSED"), ["Command"] = action!.Value.Command, ["Argument"] = action.Value.Argument });
        }
        File.WriteAllText(output, new JsonObject { ["Sequences"] = cases, ["Buttons"] = actions }.ToJsonString());
        Console.WriteLine("CHEATMENU: пять последовательностей, две исходные кнопки и возврат ввода.");
        return 0;
    }
}
