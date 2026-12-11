using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Our "SDL2" imports reach the library MonoGame ships, whatever its file is called on this system.</summary>
public sealed class SdlLibraryTests
{
    [Fact]
    public void MonoGameShipsTheFileTheResolverOpens()
    {
        // A MonoGame update that renames the file would break the game's start outside Windows only.
        var shipped = Directory.EnumerateFiles(AppContext.BaseDirectory, "*SDL2*", SearchOption.AllDirectories)
            .Select(path => Path.GetFileName(path)).ToList();
        Assert.Contains(SdlLibrary.FileName, shipped);
    }

    [Fact]
    public void TheResolverAnswersOnlyForOurImportName()
    {
        var assembly = typeof(SdlLibrary).Assembly;
        Assert.NotEqual(0, SdlLibrary.Resolve(SdlLibrary.ImportName, assembly, null));
        Assert.Equal(0, SdlLibrary.Resolve("kernel32.dll", assembly, null));
    }

    [Fact]
    public void TheImportIsCallableOnceRegistered()
    {
        // No window and no GL context in a test: the answer is 0, but the library has been found.
        SdlLibrary.Register();
        SdlLibrary.Register(typeof(SdlLibrary).Assembly); // Outside Windows a second resolver would throw.
        Assert.Equal(0, SdlLibrary.CurrentContext());
    }
}
