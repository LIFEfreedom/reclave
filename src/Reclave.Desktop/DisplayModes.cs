using System.Runtime.InteropServices;
using Reclave.Game.Client;

namespace Reclave.Desktop;

/// <summary>Каталог текущего дисплея Windows, включая частоты, отсутствующие в DisplayMode MonoGame.</summary>
internal static partial class DisplayModes
{
    public static IReadOnlyList<VideoMode> Read(out VideoMode current)
    {
        current = default;
        if (!OperatingSystem.IsWindows()) { return []; }
        var mode = new DeviceMode { Size = 220 };
        if (!EnumDisplaySettings(0, uint.MaxValue, ref mode)) { return []; }
        current = Convert(mode);
        var result = new List<VideoMode>();
        for (uint index = 0; ; index++)
        {
            mode = new DeviceMode { Size = 220 };
            if (!EnumDisplaySettings(0, index, ref mode)) { break; }
            if (mode.BitsPerPixel >= 24 && mode.Width > 0 && mode.Height > 0) { result.Add(Convert(mode)); }
        }
        if (!result.Contains(current) && current.Width > 0 && current.Height > 0) { result.Add(current); }
        return result.Distinct().ToArray();
    }

    private static VideoMode Convert(DeviceMode mode) => new((int)mode.Width, (int)mode.Height, mode.Frequency <= 1 ? 0 : (int)mode.Frequency);

    // DEVMODEW: Unicode ABI220 байт, выходные поля EnumDisplaySettingsW.
    // https://learn.microsoft.com/en-us/windows/win32/api/wingdi/ns-wingdi-devmodew
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DeviceMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(168)] public uint BitsPerPixel;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        [FieldOffset(184)] public uint Frequency;
    }

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplaySettings(nint device, uint index, ref DeviceMode mode);
}
