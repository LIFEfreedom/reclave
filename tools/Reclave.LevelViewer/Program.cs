using Reclave.LevelViewer;
using Reclave.Rendering;

// ReviewV6 #286 (#241 rest): --help, parse errors and a missing install or world end
// here, and only they borrow the parent console - the dispatch lives in ViewerCli, where
// tests see that opening the window never attaches.
if (ViewerCli.TryAnswer(args, new ViewerCli.ConsoleHost(), out var exitCode, out var launch))
{
    return exitCode;
}

SdlLibrary.Register();
try
{
    using var game = new ViewerGame(launch.Options, launch.Worlds);
    game.Run();
    return 0;
}
catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
{
    // ReviewV12 R12-8: a broken world, a screenshot that cannot be written.
    return ViewerCli.Fail(new ViewerCli.ConsoleHost(), e.Message);
}
