using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Reclave.Rendering;

/// <summary>
/// The SDL2 that MonoGame runs on, for our own imports. They name it "SDL2", which is its file on
/// Windows only; elsewhere the resolver opens the file MonoGame ships. It has to be that very copy:
/// another SDL2, even of the same version, knows nothing of MonoGame's window and GL context.
/// </summary>
public static partial class SdlLibrary
{
    /// <summary>The name our imports use.</summary>
    internal const string ImportName = "SDL2";

    private static readonly HashSet<Assembly> Registered = [];

    /// <summary>
    /// Makes the "SDL2" imports of this assembly and of <paramref name="importers"/> find the library;
    /// a host calls it before its game starts; a second call adds only what is new. On Windows the name
    /// is the file's already.
    /// </summary>
    public static void Register(params Assembly[] importers)
    {
        ArgumentNullException.ThrowIfNull(importers);
        if (OperatingSystem.IsWindows()) { return; }
        lock (Registered)
        {
            // An assembly takes one resolver and throws at the second.
            foreach (var importer in importers.Prepend(typeof(SdlLibrary).Assembly).Where(Registered.Add))
            {
                NativeLibrary.SetDllImportResolver(importer, Resolve);
            }
        }
    }

    /// <summary>An OpenGL function of the current context, or 0 when the driver has none of that name.</summary>
    [LibraryImport(ImportName, EntryPoint = "SDL_GL_GetProcAddress", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    public static partial nint GetProcAddress(string name);

    /// <summary>The OpenGL context current on this thread, or 0.</summary>
    [LibraryImport(ImportName, EntryPoint = "SDL_GL_GetCurrentContext")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    public static partial nint CurrentContext();

    /// <summary>The file MonoGame.Library.SDL ships on this system.</summary>
    internal static string FileName => OperatingSystem.IsWindows() ? "SDL2.dll"
        : OperatingSystem.IsMacOS() ? "libSDL2-2.0.0.dylib" : "libSDL2-2.0.so.0";

    // The import's own search path is not passed on: SafeDirectories leaves out the program's folder
    // here, and that is where a published build keeps the library. The overload with an assembly also
    // looks into runtimes/<rid>/native, where a development build keeps it.
    internal static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath) =>
        name == ImportName && NativeLibrary.TryLoad(FileName, typeof(SdlLibrary).Assembly, null, out var library) ? library : 0;
}
