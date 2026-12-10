using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Rendering;

namespace Reclave.Desktop;

/// <summary>Реальный текущий OpenGL-контекст, включая выбранный Optimus GPU; функции GL даёт SDL на любой системе.</summary>
internal static unsafe class GraphicsMeasurement
{
    public static string Context() => Gl.Current() is { } gl
        ? $"graphics: vendor {gl.Text(0x1F00)}; renderer {gl.Text(0x1F01)}; OpenGL {gl.Text(0x1F02)}"
        : "graphics: vendor/renderer/OpenGL unknown (no OpenGL context)";

    /// <summary>Предел текущего GPU;0 означает отсутствие расширения или активного контекста.</summary>
    public static int MaximumAnisotropy() => Gl.Current() is { } gl ? MaximumAnisotropy(gl) : 0;

    private static int MaximumAnisotropy(Gl gl)
    {
        var version = gl.Text(0x1F02);
        var supported = false;
        if (version.Length > 0 && version[0] >= '3' && version[0] <= '9')
        {
            var address = SdlLibrary.GetProcAddress("glGetStringi");
            if (address == 0) { return 0; }
            var getString = (delegate* unmanaged<uint, uint, nint>)address;
            var count = gl.Integer(0x821D);
            for (uint index = 0; index < count; index++)
            { if (AnisotropyExtension(Marshal.PtrToStringAnsi(getString(0x1F03, index)))) { supported = true; break; } }
        }
        else { supported = gl.Text(0x1F03).Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(AnisotropyExtension); }
        if (!supported) { return 0; }
        // Khronos EXT/ARB_texture_filter_anisotropic: MAX_TEXTURE_MAX_ANISOTROPY_EXT=84FFh.
        var maximum = gl.Float(0x84FF);
        return float.IsFinite(maximum) && maximum >= 1 && maximum < int.MaxValue ? (int)maximum : 0;
    }

    private static bool AnisotropyExtension(string? name) => name is "GL_EXT_texture_filter_anisotropic" or "GL_ARB_texture_filter_anisotropic";

    /// <summary>Фактический фильтр привязанной текстуры unit0, до отрисовки GUI.</summary>
    public static (int Texture, float Anisotropy)? TextureSampling()
    {
        if (Gl.Current() is not { } gl || MaximumAnisotropy(gl) == 0) { return null; }
        var previous = gl.Integer(0x84E0); // GL_ACTIVE_TEXTURE
        gl.ActiveTexture(0x84C0); // GL_TEXTURE0
        try
        {
            var texture = gl.Integer(0x8069); // GL_TEXTURE_BINDING_2D
            if (texture == 0) { return null; }
            var anisotropy = gl.TextureFloat(0x84FE);
            return float.IsFinite(anisotropy) && anisotropy >= 1 ? (texture, anisotropy) : null;
        }
        finally { gl.ActiveTexture((uint)previous); }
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

    public static string SamplingAndOutput()
    {
        if (Gl.Current() is not { } gl) { return "unavailable"; }
        var previous = gl.Integer(0x84E0);
        gl.ActiveTexture(0x84C0);
        try
        {
            List<string> values = [];
            foreach (var name in new uint[] { 0x2800, 0x2801, 0x2802, 0x2803, 0x813C, 0x813D, 0x813A, 0x813B, 0x8501 })
            {
                values.Add($"texture{name:X4}={gl.TextureFloat(name)}");
            }
            foreach (var name in new uint[] { 0x8919, 0x0B90, 0x8C89, 0x8E51, 0x80A0, 0x8CA6 })
            {
                values.Add($"output{name:X4}={gl.Integer(name)}");
            }
            var vector = stackalloc int[4];
            foreach (var name in new uint[] { 0x0C23, 0x0BA2 })
            {
                gl.Integers(name, vector);
                values.Add($"output{name:X4}={vector[0]},{vector[1]},{vector[2]},{vector[3]}");
            }
            return string.Join(";", values);
        }
        finally { gl.ActiveTexture((uint)previous); }
    }

    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicFields, typeof(Texture))]
    public static string TextureChannels(GraphicsDevice device)
    {
        if (Gl.Current() is not { } gl) { return "unavailable"; }
        var field = typeof(Texture).GetField("glTexture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var previous = gl.Integer(0x84E0);
        List<string> channels = [];
        try
        {
            for (var index = 0; index < 4; index++)
            {
                gl.ActiveTexture(0x84C0 + (uint)index);
                var bound = gl.Integer(0x8069);
                var min = gl.TextureFloat(0x2801);
                var texture = device.Textures[index];
                var sampler = device.SamplerStates[index];
                channels.Add($"{index}:cache{(texture is null ? -1 : field?.GetValue(texture))},bound{bound},levels{texture?.LevelCount},min{min},sampler{sampler.Filter}/{sampler.AddressU}/{sampler.AddressV}");
            }
            return string.Join(";", channels);
        }
        finally { gl.ActiveTexture((uint)previous); }
    }

    /// <summary>Функции GL текущего контекста: адреса берутся заново на каждый замер, после смены контекста старые не живут.</summary>
    private readonly struct Gl
    {
        private readonly delegate* unmanaged<uint, int*, void> _integers;
        private readonly delegate* unmanaged<uint, float*, void> _floats;
        private readonly delegate* unmanaged<uint, uint, float*, void> _textureFloats;
        private readonly delegate* unmanaged<uint, nint> _string;
        private readonly delegate* unmanaged<uint, void> _activeTexture;

        private Gl(nint integers, nint floats, nint textureFloats, nint text, nint activeTexture)
        {
            _integers = (delegate* unmanaged<uint, int*, void>)integers;
            _floats = (delegate* unmanaged<uint, float*, void>)floats;
            _textureFloats = (delegate* unmanaged<uint, uint, float*, void>)textureFloats;
            _string = (delegate* unmanaged<uint, nint>)text;
            _activeTexture = (delegate* unmanaged<uint, void>)activeTexture;
        }

        /// <summary>null без активного контекста или когда драйвер не отдал одну из функций.</summary>
        public static Gl? Current()
        {
            if (SdlLibrary.CurrentContext() == 0) { return null; }
            var integers = SdlLibrary.GetProcAddress("glGetIntegerv");
            var floats = SdlLibrary.GetProcAddress("glGetFloatv");
            var textureFloats = SdlLibrary.GetProcAddress("glGetTexParameterfv");
            var text = SdlLibrary.GetProcAddress("glGetString");
            var activeTexture = SdlLibrary.GetProcAddress("glActiveTexture");
            return integers == 0 || floats == 0 || textureFloats == 0 || text == 0 || activeTexture == 0
                ? null : new Gl(integers, floats, textureFloats, text, activeTexture);
        }

        public string Text(uint name) => Marshal.PtrToStringAnsi(_string(name)) ?? "unknown";

        public int Integer(uint name)
        {
            var value = 0;
            _integers(name, &value);
            return value;
        }

        public void Integers(uint name, int* values) => _integers(name, values);

        public float Float(uint name)
        {
            var value = 0f;
            _floats(name, &value);
            return value;
        }

        /// <summary>Параметр текстуры GL_TEXTURE_2D активного блока.</summary>
        public float TextureFloat(uint name)
        {
            var value = 0f;
            _textureFloats(0x0DE1, name, &value);
            return value;
        }

        public void ActiveTexture(uint unit) => _activeTexture(unit);
    }
}
