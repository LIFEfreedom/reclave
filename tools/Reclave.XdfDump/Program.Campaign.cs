using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int CampaignCheck(string directory)
    {
        var files = new ResourceManager(directory);
        var path = files.FindFile(@"Registry\Campaign.xrg") ?? throw new InvalidDataException("Нет Campaign.xrg.");
        var definition = CampaignDefinition.Load(path);
        var equipment = new CampaignEquipment(files.RpgTemplates);
        var factory = new RpgFactory(files.RpgTemplates);
        var itemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var models = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void CheckEquipment(RegistryNode state)
        {
            equipment.Validate(new CampaignProgress(definition, state), files.Templates);
            foreach (var character in state.Find("CHARACTERS")?.Children ?? [])
            {
                foreach (var name in (character.Find("ITEMS")?.Children ?? []).Concat(character.Find("AVAILABLEITEMS")?.Children ?? []).Select(i => i.Key))
                {
                    var item = equipment.Item(name) ?? throw new InvalidDataException($"Нет предмета {name}.");
                    if (factory.Create(name) is not RpgItem rpg || item.Type != rpg.ItemType || item.Price != rpg.Price)
                    { throw new InvalidDataException($"Каталог/RPG расходятся для {name}."); }
                    itemIds.Add(name);
                    var model = "Player_" + character.Key + (item.Type >> 8 == 2 && item.Quantity > 0 ? "A" + item.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
                    if (files.Templates.Find(model) is null) { throw new InvalidDataException($"Нет модели героя {model}."); }
                    models.Add(model);
                }
            }
        }
        var variants = 0; var worlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var challenge in definition.Challenges)
        {
            var characters = challenge.FindAll("CHARACTER").SelectMany(c => c.Value.Split('+', StringSplitOptions.TrimEntries)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var character in characters.Count == 0 ? new List<string?> { null } : characters.Cast<string?>())
            {
                var evaluated = definition.Challenge(challenge.Key, character)!;
                variants++;
                if (evaluated.GetValue("MAP") is { Length: > 0 } map)
                {
                    if (files.GetWorld(map) is null) { throw new InvalidDataException($"{challenge.Key}/{character}: нет мира {map}."); }
                    worlds.Add(map);
                }
                else if (evaluated.GetValue("CUTSCENE_STORYBOOKID") is not { Length: > 0 })
                { throw new InvalidDataException($"{challenge.Key}/{character}: нет мира или сторибука."); }
                foreach (var key in new[] { "CUTSCENE_SELECT", "CUTSCENE_WIN" })
                {
                    foreach (var cutscene in (evaluated.GetValue(key) ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (definition.Challenge(cutscene)?.GetValue("TYPE")?.Equals("cutscene", StringComparison.OrdinalIgnoreCase) != true)
                        { throw new InvalidDataException($"{challenge.Key}: неизвестный ролик {cutscene}."); }
                    }
                }
            }
        }
        foreach (var name in new[] { "Light", "Dark" })
        {
            var progress = new CampaignProgress(definition, definition.NewGame(name, 1));
            var state = progress.SaveState();
            CheckEquipment(state);
            foreach (var challenge in state.Find("CAMPAIGN")!.Children)
            {
                if (definition.Challenge(challenge.Key) is null || progress.Characters(challenge.Key).Count == 0)
                { throw new InvalidDataException($"{name}: недостижимое начальное испытание {challenge.Key}."); }
            }
            Console.WriteLine($"{name}: исходный прогресс, золото={progress.Gold}, доступных испытаний={state.Find("CAMPAIGN")!.Children.Count}.");
        }
        var saves = 0;
        if (Directory.EnumerateDirectories(directory).FirstOrDefault(d => Path.GetFileName(d).Equals("Save", StringComparison.OrdinalIgnoreCase)) is { } saveDirectory)
        {
            foreach (var save in Directory.EnumerateFiles(saveDirectory, "gamestate.xrg", SearchOption.AllDirectories))
            {
                var before = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(save));
                var state = CampaignSave.Load(save);
                CheckEquipment(state);
                var progress = new CampaignProgress(definition, state);
                var encoded = CampaignSave.Encode(state);
                if (!CampaignSave.Encode(CampaignSave.Decode(encoded)).AsSpan().SequenceEqual(encoded))
                { throw new InvalidDataException("Повторная запись меняет реестр сохранения."); }
                if (!before.AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(save))))
                { throw new InvalidDataException("Исходное сохранение изменилось."); }
                saves++;
                Console.WriteLine($"Сохранение {Path.GetFileName(Path.GetDirectoryName(save))}: {progress.Name}, GOLD={progress.Gold}, CRC/повторная запись проверены, исходный SHA256={Convert.ToHexString(before)}.");
            }
        }
        Console.WriteLine($"Кампания: {definition.Challenges.Count} испытаний, {variants} вариантов персонажей, {worlds.Count} миров, {saves} оригинальных сохранений. Переходы/GUI/прохождение здесь не проверяются.");
        Console.WriteLine($"Снаряжение: {itemIds.Count} предметов, каталог/цены/типы RPG совпали; {models.Count} шаблонов героев/брони найдены.");
        return 0;
    }
}
