using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV6 #286 (#254 rest): the message-box owner must be the SDL window's
/// real HWND - GameWindow.Handle is an SDL_Window*, and both mutants (returning it
/// unchanged, returning Window.Handle from the game) leave the box invisible.</summary>
public sealed partial class WindowOwnerTests
{
    [Fact]
    public void HiddenSdlWindowYieldsItsHwnd()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        Assert.Equal(0, Init(0x20));
        var window = CreateWindow("owner-probe", 0, 0, 64, 64, 8);
        try
        {
            Assert.True(window != 0, "SDL_CreateWindow failed: " + Marshal.PtrToStringUTF8(GetError()));
            var owner = DisplayModes.WindowOwner(window);
            Assert.True(owner != 0);
            Assert.True(owner != window);
            Assert.True(IsWindow(owner));
        }
        finally
        {
            if (window != 0) { DestroyWindow(window); }
            Quit(0x20);
        }
    }

    [Fact]
    public void PreventFullscreenMinimizeSetsTheSdlHint()
    {
        // ReviewV7 D7-8: decision 26 in docs/decisions.md - the game sets the hint
        // right before its owned box, so the box does not hide with a minimized
        // fullscreen window and Alt+Tab keeps SDL's default otherwise.
        if (!OperatingSystem.IsWindows()) { return; }
        Assert.Equal(0, Init(0x20));
        try
        {
            DisplayModes.PreventFullscreenMinimize();
            Assert.Equal("0", Marshal.PtrToStringUTF8(GetHint("SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS")));
        }
        finally { Quit(0x20); }
    }

    [LibraryImport("SDL2", EntryPoint = "SDL_GetHint", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial nint GetHint(string name);

    // Counted, unlike SDL_Quit: that one closes the video of GraphicsHost too, which lives in this process.
    [LibraryImport("SDL2", EntryPoint = "SDL_InitSubSystem")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int Init(uint flags);

    [LibraryImport("SDL2", EntryPoint = "SDL_CreateWindow", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial nint CreateWindow(string title, int x, int y, int width, int height, uint flags);

    [LibraryImport("SDL2", EntryPoint = "SDL_DestroyWindow")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void DestroyWindow(nint window);

    [LibraryImport("SDL2", EntryPoint = "SDL_QuitSubSystem")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void Quit(uint flags);

    [LibraryImport("SDL2", EntryPoint = "SDL_GetError")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial nint GetError();

    [LibraryImport("user32.dll", EntryPoint = "IsWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);
}
