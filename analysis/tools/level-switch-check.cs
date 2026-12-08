#:property IsAotCompatible=false
#:property PublishAot=false
#:property EnableTrimAnalyzer=false
#:property EnableAotAnalyzer=false
// Проверка собранных DesktopGame и ViewerGame без окна и графического устройства.
// После Release-сборки: dotnet run analysis/tools/level-switch-check.cs -- <путь к репозиторию>
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

var root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
var desktop = Path.Combine(root, "src/Reclave.Desktop/bin/Release/net10.0");
var viewer = Path.Combine(root, "tools/Reclave.LevelViewer/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    var path = new[] { desktop, viewer }.Select(dir => Path.Combine(dir, name.Name + ".dll")).FirstOrDefault(File.Exists);
    return path is null ? null : AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
};
var sbz1 = args.Length > 1 ? Path.GetFullPath(args[1]) : @"C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1";
var sourceRoot = args.Length > 2 ? Path.GetFullPath(args[2]) : root;
var worldsDirectory = Path.Combine(sbz1, "Worlds");
var expectedLevels = Directory.GetFiles(worldsDirectory).Where(path => Path.GetExtension(path).Equals(".xw", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
foreach (var source in new[] { "src/Reclave.Desktop/Program.cs", "tools/Reclave.LevelViewer/Program.cs" })
{
    var program = File.ReadAllText(Path.Combine(sourceRoot, source));
    var match = System.Text.RegularExpressions.Regex.Match(program, "var worlds = Directory\\.EnumerateFiles\\(worldsDirectory, \"\\*\\.xw\", SearchOption\\.(\\w+)\\)");
    Require(match.Success, "Не найден вызов формирования списка уровней: " + source);
    var search = Enum.Parse<SearchOption>(match.Groups[1].Value);
    var levels = Directory.EnumerateFiles(worldsDirectory, "*.xw", search).Order(StringComparer.OrdinalIgnoreCase).ToList();
    Require(expectedLevels.SetEquals(levels), "Список приложения содержит служебные ресурсы или потерял корневой уровень: " + source);
    Require(!program.Contains("worlds.Insert", StringComparison.Ordinal), "Явный старт добавляется в цикл: " + source);
    Console.WriteLine($"{source}: {levels.Count} корневых уровней, служебные ресурсы исключены");
}
var checks = 0;
foreach (var (directory, assemblyName, typeName) in new[]
{
    (desktop, "reclave.dll", "Reclave.Desktop.DesktopGame"),
    (viewer, "levelviewer.dll", "Reclave.LevelViewer.ViewerGame"),
})
{
    var type = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(directory, assemblyName)).GetType(typeName, true)!;
    var select = type.GetMethod("SelectWorld", BindingFlags.Instance | BindingFlags.NonPublic)!;
    foreach (var (levels, index, forward, expected) in new (string[], int, bool, string?)[]
    {
        ([], -1, true, null), ([], -1, false, null),
        (["a"], -1, true, "a"), (["a"], -1, false, "a"),
        (["a"], 0, true, "a"), (["a"], 0, false, "a"),
        (["a", "b", "c"], -1, true, "a"), (["a", "b", "c"], -1, false, "c"),
        (["a", "b", "c"], 0, true, "b"), (["a", "b", "c"], 0, false, "c"),
        (["a", "b", "c"], 1, true, "c"), (["a", "b", "c"], 1, false, "a"),
        (["a", "b", "c"], 2, true, "a"), (["a", "b", "c"], 2, false, "b"),
    })
    {
        var game = RuntimeHelpers.GetUninitializedObject(type);
        Set(game, "_worlds", levels.ToList());
        Set(game, "_worldIndex", index);
        Set(game, "_world", "Prefab\\SiegeTower");
        var actual = (string?)select.Invoke(game, [forward]);
        Require(actual == expected, $"{typeName}: index={index}, forward={forward}, expected={expected}, actual={actual}");
        Require((string)Get(game, "_world")! == (expected ?? "Prefab\\SiegeTower"), "Текущий мир не соответствует выбору");
        if (levels.Length > 0)
        {
            var seen = new HashSet<string>();
            for (var i = 0; i < levels.Length; i++)
            {
                seen.Add((string)select.Invoke(game, [forward])!);
            }
            Require(seen.SetEquals(levels), "Полный цикл потерял уровень или включил служебный ресурс");
        }
        checks++;
    }
    Console.WriteLine($"{typeName}: 14 сценариев переключения пройдены");
}
Console.WriteLine($"PASS: {checks} сценариев, проверки состояния и полного цикла");

static void Set(object instance, string name, object value) => instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);
static object? Get(object instance, string name) => instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance);
static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
