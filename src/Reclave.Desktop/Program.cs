using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Formats.DataFiles;
using Reclave.Rendering;

// Our SDL2 imports have to find MonoGame's copy; its file has another name outside Windows.
SdlLibrary.Register(typeof(DisplayModes).Assembly);

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    var message = "Unhandled: " + (e.ExceptionObject?.ToString() ?? "unknown");
    HostLog.WriteErrorLine(message);
    HostLog.ShowBox(message);
};
TaskScheduler.UnobservedTaskException += (_, e) => { HostLog.WriteLine("Unobserved: " + e.Exception); e.SetObserved(); };

// ReviewV6 #286 (#241 rest): --help, --find and parse errors end here, and only they
// borrow the parent console - the dispatch lives in DesktopCli, where tests see that a
// game launch never attaches.
if (DesktopCli.TryAnswer(args, new DesktopCli.ConsoleHost(), out var exitCode, out var options))
{
    return exitCode;
}

// ReviewV6 #286 (D6-10, D6-11): the log starts with the game, not with the CLI
// branches above - ten --help runs used to evict every game log from the rotation,
// and a redirected --help file opened with the two log header lines.
HostLog.Begin(Path.Combine(UserDirectory.Root, "logs"));

// The remake runs only on an original install: every resource is read from there.
var gameDirectory = GameLocator.Find(options.GameDirectory);
if (gameDirectory is null)
{
    return Fail("No Enclave install found." + Environment.NewLine
        + "Reclave needs the original Enclave (Steam or GOG). It searched RECLAVE_GAME, the saved and current folders, Steam (including extra libraries) and GOG; the log above names what each candidate misses." + Environment.NewLine
        + "Install the game, or point to its folder (the one containing Sbz1): reclave --game <Enclave folder> or set RECLAVE_GAME.");
}
if (!GameLocator.IsInstall(gameDirectory))
{
    return Fail($"No Enclave install at '{gameDirectory}' (expected Sbz1\\CompiledTextures.xtc, Sbz1\\Waves_*.xwc and Sbz1\\Worlds). Use --game.");
}
options.GameDirectory = gameDirectory;
if (options.WritesIntoInstall(gameDirectory) is { } key)
{
    return Fail($"{key} points into the Enclave install '{gameDirectory}'; the remake writes nothing there. Choose a folder outside it.");
}
// IsInstall found both, in whatever case the install names them.
var sbz1 = DataPath.Find(gameDirectory, "Sbz1")!;
var worldsDirectory = DataPath.Find(sbz1, "Worlds")!;
var files = new ResourceManager(sbz1);
Reclave.Game.CampaignProgress? campaign;
try { campaign = options.OpenCampaign(files); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
{
    return Fail(e.Message);
}
var start = files.FindFile(ResourceManager.WorldPath(options.World));
if (start is null)
{
    return Fail($"No world '{options.World}' under {Path.Combine(sbz1, "Worlds")}.");
}

// В цикл входят только корневые уровни; явный старт может быть префабом.
var worlds = DataPath.EnumerateFiles(worldsDirectory, "*.xw")
    .Select(path => Path.ChangeExtension(Path.GetRelativePath(worldsDirectory, path), null)!)
    .Order(StringComparer.OrdinalIgnoreCase)
    .ToList();
var startName = Path.ChangeExtension(Path.GetRelativePath(worldsDirectory, start), null)!;
try
{
    using var game = new DesktopGame(options, sbz1, worlds, startName, campaign);
    game.Run();
    return game.ExitCode;
}
catch (Exception e)
{
    // A busy --host port, a broken world, any startup or run failure: logged and boxed, not silent.
    return Fail(e.ToString());
}

// A fatal error: the full message goes to stderr (so the session game.err.log gets it -
// ReviewV4 No.232, D4-2) and the log tee duplicates it into the log file; the box shows
// the first line and the log path.
static int Fail(string message)
{
    HostLog.WriteErrorLine(message);
    HostLog.ShowBox(message);
    return 1;
}
