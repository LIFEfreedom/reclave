using System.Globalization;
using Reclave.Formats.Images;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Engine;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int CreditsSeed(string directory, string campaign, string output)
    {
        if (campaign is not ("Light" or "Dark")) { throw new ArgumentException("Кампания титров: Light или Dark."); }
        var definition = CampaignDefinition.Load(Path.Combine(directory, "Registry", "Campaign.xrg"));
        var state = definition.NewGame(campaign, 1);
        var id = campaign == "Light" ? "l_endcredits" : "d_endcredits";
        if (definition.Challenge(id)?.GetValue("TYPE") != "cutscene") { throw new InvalidDataException("Нет финального ролика кампании."); }
        state.Find("CAMPAIGN")!.SetValue(id, "");
        CampaignSave.Save(output, state);
        Console.WriteLine($"Диагностический профиль: {campaign}, открыт {id}; {output}.");
        return 0;
    }

    private static int GuiCheck(string directory, string? save = null)
    {
        var count = 0;
        foreach (var name in new[] { "P3Wnd", "P3Inv0" })
        {
            var root = RegistryText.Load(Path.Combine(directory, "Gui", name + ".xrg"));
            var windows = root.FindAll("WINDOW").ToList();
            foreach (var window in windows) { var gui = new GuiWindow(window); gui.MoveFocus(1); gui.MoveFocus(-1); }
            Console.WriteLine($"{name}: {windows.Count} деревьев разобраны; ввод/рисование специальных классов здесь не проверяются.");
            count += windows.Count;
        }
        using var textures = TextureContainer.Open(Path.Combine(directory, "CompiledTextures.xtc"));
        var definition = CampaignDefinition.Load(Path.Combine(directory, "Registry", "Campaign.xrg"));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "GUI_GenericLocation" };
        foreach (var campaign in new[] { "light", "dark" })
        {
            var data = definition.Campaign(campaign)!;
            names.Add(data.GetValue("MAPSURFACE")!); names.Add(data.GetValue("BRIEFINGTEXTURE")!);
        }
        foreach (var name in definition.Challenges.Select(c => c.GetValue("LOCATION")).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var location = definition.Location(name) ?? throw new InvalidDataException($"Нет места '{name}'.");
            var position = location.GetValue("POSITION")!.Split(',', StringSplitOptions.TrimEntries);
            if (position.Length != 2 || position.Any(p => !float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !float.IsFinite(number)))
            { throw new InvalidDataException($"Неверные координаты места '{name}'."); }
            if (location.GetValue("ICONSURFACE") is { } icon) { names.Add(icon); }
        }
        foreach (var name in names)
        {
            var info = textures.Find(name) ?? throw new InvalidDataException($"Нет текстуры GUI '{name}'.");
            _ = ImageDecoder.ToRgba(textures.ReadMip(info, 0));
        }
        // Диагностика совпадающего имени материала: операции XSU могут отличаться от GUI-контекста.
        var surfaces = SurfaceContainer.ReadCompiled(Path.Combine(directory, "surfaces", "CompiledSurfaces.xsu"));
        foreach (var surface in surfaces.Where(s => s.Name.Equals("GUI_MAP01", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var layer in surface.Sequences.SelectMany(s => s.KeyFrames).SelectMany(f => f.Layers))
            { Console.WriteLine($"GUI_MAP01 XSU: {layer.Texture}, {layer.RasterMode}, mapping={layer.Mapping}, flags={layer.Flags}; " + string.Join(';', layer.Operations.Select(o => o.Name + "=" + string.Join(',', o.Parameters)))); }
        }
        Console.WriteLine($"GUI: {count} деревьев, {names.Count} текстур карты/мест/брифинга; первые mip декодированы.");
        if (save is not null)
        {
            var progress = new CampaignProgress(definition, CampaignSave.Load(save));
            var files = new ResourceManager(directory); var equipment = new CampaignEquipment(files.RpgTemplates);
            equipment.Validate(progress, files.Templates);
            Console.WriteLine($"GUI save: {progress.Name}, {progress.LastChallenge}, герой {progress.PlayerCharacter(0)}, свободное золото {equipment.FreeGold(progress, 0)}, ITEMS {progress.PlayerItems(0).Count}.");
        }
        return 0;
    }
}
