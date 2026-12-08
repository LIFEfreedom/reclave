using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Game.Client;

namespace Reclave.Desktop;

internal static partial class DisplayModes
{
    // SDL_Window*: GameWindow.Handle в используемом MonoGame DesktopGL 3.8.6.1.
    // SDL2 ABI: Uint32 format, int w/h/refresh_rate, void* driverdata.
    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlMode
    {
        public uint Format;
        public int Width, Height, RefreshRate;
        public nint DriverData;
        public readonly VideoMode Value => new(Width, Height, Math.Max(0, RefreshRate));
    }

    public static IReadOnlyList<VideoMode> Read(nint window, out VideoMode current)
    {
        var display = WindowDisplayIndex(window);
        if (display < 0 || CurrentDisplayMode(display, out var mode) != 0) { throw SdlError(); }
        current = mode.Value;
        return ReadDisplay(display, current);
    }

    public static int DisplayIndex(nint window)
    {
        var display = WindowDisplayIndex(window);
        if (display < 0) { throw SdlError(); }
        return display;
    }

    public static IReadOnlyList<VideoDisplay> Displays()
    {
        var count = NumberOfDisplays();
        if (count <= 0) { throw SdlError(); }
        var displays = new List<VideoDisplay>();
        for (var display = 0; display < count; display++)
        {
            if (DesktopDisplayMode(display, out var mode) != 0) { throw SdlError(); }
            var name = Marshal.PtrToStringUTF8(DisplayName(display)) ?? "Display";
            displays.Add(new VideoDisplay(display, $"{display + 1}: {name}", mode.Value, ReadDisplay(display, mode.Value)));
        }
        return displays;
    }

    private static VideoMode[] ReadDisplay(int display, VideoMode current)
    {
        var count = NumberOfDisplayModes(display);
        if (count < 0) { throw SdlError(); }
        var result = new List<VideoMode> { current };
        for (var index = 0; index < count; index++)
        {
            if (DisplayMode(display, index, out var mode) != 0) { throw SdlError(); }
            if (mode.Width > 0 && mode.Height > 0) { result.Add(mode.Value); }
        }
        return result.Distinct().ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlBounds { public int X, Y, Width, Height; }

    public static SdlBounds Bounds(int display, bool usable = false)
    {
        var result = usable ? DisplayUsableBounds(display, out var bounds) : DisplayBounds(display, out bounds);
        if (result != 0) { throw SdlError(); }
        return bounds;
    }

    public static SdlMode WindowMode(nint window)
    {
        if (GetWindowDisplayMode(window, out var mode) != 0) { throw SdlError(); }
        return mode;
    }

    public static bool Visible(nint window) => (WindowFlags(window) & 4) != 0;

    public static void Select(nint window, VideoMode value)
    {
        var display = WindowDisplayIndex(window);
        if (display < 0) { throw SdlError(); }
        var count = NumberOfDisplayModes(display);
        if (count < 0) { throw SdlError(); }
        for (var index = 0; index < count; index++)
        {
            if (DisplayMode(display, index, out var mode) != 0) { throw SdlError(); }
            if (mode.Value == value) { Restore(window, mode); return; }
        }
        throw new InvalidOperationException("Выбранный видеорежим больше не доступен на дисплее окна.");
    }

    public static void Restore(nint window, SdlMode mode)
    { if (SetWindowDisplayMode(window, in mode) != 0) { throw SdlError(); } }

    private static InvalidOperationException SdlError() => new("SDL: " + Marshal.PtrToStringUTF8(GetError()));

    [LibraryImport("SDL2", EntryPoint = "SDL_GetNumVideoDisplays")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int NumberOfDisplays();
    [LibraryImport("SDL2", EntryPoint = "SDL_GetDisplayName")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial nint DisplayName(int display);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetDesktopDisplayMode")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int DesktopDisplayMode(int display, out SdlMode mode);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetDisplayBounds")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int DisplayBounds(int display, out SdlBounds bounds);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetDisplayUsableBounds")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int DisplayUsableBounds(int display, out SdlBounds bounds);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetWindowDisplayIndex")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int WindowDisplayIndex(nint window);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetNumDisplayModes")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int NumberOfDisplayModes(int display);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetDisplayMode")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int DisplayMode(int display, int index, out SdlMode mode);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetCurrentDisplayMode")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int CurrentDisplayMode(int display, out SdlMode mode);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetWindowDisplayMode")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int GetWindowDisplayMode(nint window, out SdlMode mode);
    [LibraryImport("SDL2", EntryPoint = "SDL_SetWindowDisplayMode")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int SetWindowDisplayMode(nint window, in SdlMode mode);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetError")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial nint GetError();
    [LibraryImport("SDL2", EntryPoint = "SDL_GetWindowFlags")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial uint WindowFlags(nint window);
    /// <summary>ReviewV6 #286 (D6-8): SDL minimizes an exclusive fullscreen window on
    /// focus loss by default, and an owned box hides with it - keep the window up.
    /// Decision 26: called right before the owned box only (SDL reads the hint at the
    /// focus loss), so Alt+Tab minimizes a fullscreen game as SDL does by default.</summary>
    public static void PreventFullscreenMinimize()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        try { SetHint("SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS", "0"); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }

    [LibraryImport("SDL2", EntryPoint = "SDL_SetHint", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int SetHint(string name, string value);

    // ReviewV5 #254 (D5-2): GameWindow.Handle is an SDL_Window*, not an HWND - a message
    // box owned by it never shows (CreateWindowEx fails with 1400). Resolve the real HWND
    // through SDL_GetWindowWMInfo; anything unexpected falls back to no owner (0), which
    // still shows the box on top (MB_TOPMOST in HostLog.MessageBoxFlags).
    public static nint WindowOwner(nint window)
    {
        if (window == 0 || !OperatingSystem.IsWindows()) { return 0; }
        try
        {
            GetVersion(out var version);
            var info = new SdlSysWMInfo
            {
                VersionMajor = version.Major,
                VersionMinor = version.Minor,
                VersionPatch = version.Patch,
            };
            if (GetWindowWMInfo(window, ref info) == 0
                || info.Subsystem != SdlSubsystemWindows
                || info.Window == 0) { return 0; }
            return IsWindow(info.Window) ? info.Window : 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return 0;
        }
    }

    // SDL_version (SDL_version.h): three bytes, filled by SDL_GetVersion.
    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlVersion
    {
        public byte Major;
        public byte Minor;
        public byte Patch;
    }

    // SDL_SysWMinfo (SDL_syswm.h) head: version, subsystem, then the union whose first
    // member on Windows is win.window (HWND). The union is 64 bytes; over-allocating is
    // safe because SDL only writes the version, the subsystem and the union.
    [StructLayout(LayoutKind.Sequential, Size = 128)]
    internal struct SdlSysWMInfo
    {
        public byte VersionMajor;
        public byte VersionMinor;
        public byte VersionPatch;
        private readonly byte _padding;
        public int Subsystem;
        public nint Window;
    }

    private const int SdlSubsystemWindows = 1;

    [LibraryImport("SDL2", EntryPoint = "SDL_GetVersion")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void GetVersion(out SdlVersion version);
    [LibraryImport("SDL2", EntryPoint = "SDL_GetWindowWMInfo")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int GetWindowWMInfo(nint window, ref SdlSysWMInfo info);
    [LibraryImport("user32.dll", EntryPoint = "IsWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);
}
