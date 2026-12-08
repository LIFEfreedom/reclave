using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Desktop;

/// <summary>Реальный текущий OpenGL-контекст, включая выбранный Optimus GPU.</summary>
internal static partial class GraphicsMeasurement
{
    public static string Context() => OperatingSystem.IsWindows()
        ? $"graphics: vendor {Text(0x1F00)}; renderer {Text(0x1F01)}; OpenGL {Text(0x1F02)}"
        : "graphics: vendor/renderer/OpenGL unknown (Windows probe unavailable)";

    private static string Text(uint name) => Marshal.PtrToStringAnsi(GlGetString(name)) ?? "unknown";

    /// <summary>Предел текущего GPU;0 означает отсутствие расширения или активного контекста.</summary>
    public static unsafe int MaximumAnisotropy()
    {
        if (!OperatingSystem.IsWindows() || WglGetCurrentContext() == 0) { return 0; }
        var version = Text(0x1F02);
        var supported = false;
        if (version.Length > 0 && version[0] >= '3' && version[0] <= '9')
        {
            var address = WglGetProcAddress("glGetStringi");
            if (address == 0 || address == 1 || address == 2 || address == 3 || address == -1) { return 0; }
            var getString = (delegate* unmanaged[Stdcall]<uint, uint, nint>)address;
            GlGetInteger(0x821D, out var count);
            for (uint index = 0; index < count; index++)
            { if (AnisotropyExtension(Marshal.PtrToStringAnsi(getString(0x1F03, index)))) { supported = true; break; } }
        }
        else { supported = Text(0x1F03).Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(AnisotropyExtension); }
        if (!supported) { return 0; }
        // Khronos EXT/ARB_texture_filter_anisotropic: MAX_TEXTURE_MAX_ANISOTROPY_EXT=84FFh.
        GlGetFloat(0x84FF, out var maximum);
        return float.IsFinite(maximum) && maximum >= 1 && maximum < int.MaxValue ? (int)maximum : 0;
    }

    private static bool AnisotropyExtension(string? name) => name is "GL_EXT_texture_filter_anisotropic" or "GL_ARB_texture_filter_anisotropic";

    /// <summary>Фактический фильтр привязанной текстуры unit0, до отрисовки GUI.</summary>
    public static unsafe (int Texture, float Anisotropy)? TextureSampling()
    {
        if (MaximumAnisotropy() == 0) { return null; }
        var address = WglGetProcAddress("glActiveTexture");
        if ((nuint)address <= 3 || address == -1) { return null; }
        var active = (delegate* unmanaged[Stdcall]<uint, void>)address;
        GlGetInteger(0x84E0, out var previous); // GL_ACTIVE_TEXTURE
        active(0x84C0); // GL_TEXTURE0
        try
        {
            GlGetInteger(0x8069, out var texture); // GL_TEXTURE_BINDING_2D
            if (texture == 0) { return null; }
            GlGetTextureFloat(0x0DE1, 0x84FE, out var anisotropy);
            return float.IsFinite(anisotropy) && anisotropy >= 1 ? (texture, anisotropy) : null;
        }
        finally { active((uint)previous); }
    }

    /// <summary>Диагностика: ожидаемая текстура, кэш MonoGame и фактическая привязка OpenGL unit0.</summary>
    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicFields, typeof(Texture))]
    public static (int Expected, int Cached, int Bound) TextureBinding(Texture texture)
    {
        var field = typeof(Texture).GetField("glTexture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var expected = field?.GetValue(texture) is int id ? id : -1;
        var cached = texture.GraphicsDevice.Textures[0] is { } current && field?.GetValue(current) is int cacheId ? cacheId : -1;
        return (expected, cached, TextureSampling()?.Texture ?? -1);
    }

    public static unsafe string SamplingAndOutput()
    {
        var address = WglGetProcAddress("glActiveTexture");
        if ((nuint)address <= 3 || address == -1) { return "unavailable"; }
        var active = (delegate* unmanaged[Stdcall]<uint, void>)address;
        GlGetInteger(0x84E0, out var previous);
        active(0x84C0);
        try
        {
            List<string> values = [];
            foreach (var name in new uint[] { 0x2800, 0x2801, 0x2802, 0x2803, 0x813C, 0x813D, 0x813A, 0x813B, 0x8501 })
            {
                GlGetTextureFloat(0x0DE1, name, out var value);
                values.Add($"texture{name:X4}={value}");
            }
            foreach (var name in new uint[] { 0x8919, 0x0B90, 0x8C89, 0x8E51, 0x80A0, 0x8CA6 })
            {
                GlGetInteger(name, out var value);
                values.Add($"output{name:X4}={value}");
            }
            var vector = stackalloc int[4];
            foreach (var name in new uint[] { 0x0C23, 0x0BA2 })
            {
                GlGetIntegers(name, vector);
                values.Add($"output{name:X4}={vector[0]},{vector[1]},{vector[2]},{vector[3]}");
            }
            return string.Join(";", values);
        }
        finally { active((uint)previous); }
    }

    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicFields, typeof(Texture))]
    public static unsafe string TextureChannels(GraphicsDevice device)
    {
        var address = WglGetProcAddress("glActiveTexture");
        if ((nuint)address <= 3 || address == -1) { return "unavailable"; }
        var active = (delegate* unmanaged[Stdcall]<uint, void>)address;
        var field = typeof(Texture).GetField("glTexture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        GlGetInteger(0x84E0, out var previous);
        List<string> channels = [];
        try
        {
            for (var index = 0; index < 4; index++)
            {
                active(0x84C0 + (uint)index);
                GlGetInteger(0x8069, out var bound);
                GlGetTextureFloat(0x0DE1, 0x2801, out var min);
                var texture = device.Textures[index];
                var sampler = device.SamplerStates[index];
                channels.Add($"{index}:cache{(texture is null ? -1 : field?.GetValue(texture))},bound{bound},levels{texture?.LevelCount},min{min},sampler{sampler.Filter}/{sampler.AddressU}/{sampler.AddressV}");
            }
            return string.Join(";", channels);
        }
        finally { active((uint)previous); }
    }

    [LibraryImport("opengl32.dll", EntryPoint = "wglGetCurrentContext")]
    private static partial nint WglGetCurrentContext();

    [LibraryImport("opengl32.dll", EntryPoint = "wglGetProcAddress", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint WglGetProcAddress(string name);

    [LibraryImport("opengl32.dll", EntryPoint = "glGetIntegerv")]
    private static partial void GlGetInteger(uint name, out int value);

    [LibraryImport("opengl32.dll", EntryPoint = "glGetIntegerv")]
    private static unsafe partial void GlGetIntegers(uint name, int* values);

    [LibraryImport("opengl32.dll", EntryPoint = "glGetFloatv")]
    private static partial void GlGetFloat(uint name, out float value);

    [LibraryImport("opengl32.dll", EntryPoint = "glGetTexParameterfv")]
    private static partial void GlGetTextureFloat(uint target, uint name, out float value);

    [LibraryImport("opengl32.dll", EntryPoint = "glGetString")]
    private static partial nint GlGetString(uint name);
}
