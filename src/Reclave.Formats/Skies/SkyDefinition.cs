using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;

namespace Reclave.Formats.Skies;

/// <summary>Layer kinds in the order of the engine's name table (MXR.dll, 10141260).</summary>
public enum SkyLayerType
{
    Void,

    /// <summary>A textured plane above the viewer (clouds): params = height, half size, texture repeat, scroll speed.</summary>
    Sky,

    /// <summary>A box around the viewer filled with the surface (the clear colour).</summary>
    EnvBox,

    Sprite,
    FogColor,
    LightState,

    /// <summary>A sky box: the surface's texture list holds the six faces.</summary>
    Box,
}

/// <summary>
/// One key of a sky layer (CSkyLayerKey, 76 bytes in memory). Keys follow each other for
/// <see cref="Duration"/> seconds and are interpolated; a key whose <see cref="Color"/> has zero
/// alpha hides the layer.
/// </summary>
public sealed record SkyLayerKey(
    int Flags,
    float Duration,
    string Surface,
    uint Color,
    uint Color2,
    uint Color3,
    uint Color4,
    Vector3 Position,
    Vector4 Parameters,
    float DepthFogScale,
    float Priority);

public sealed record SkyLayer(SkyLayerType Type, IReadOnlyList<SkyLayerKey> Keys);

/// <summary>
/// A sky of Sbz1\skies\Sky_*.xrg: <c>*skytrack</c> with <c>*skylayer</c> blocks (<c>*type</c>, then
/// <c>*key</c> blocks). Read as CXR_Model_Sky reads it (MXR.dll 10075820, 10078760, 100784A0);
/// see analysis/formats/sky.md. The surfaces the keys name come from Surf_Sky_*.xtx.
/// </summary>
public sealed class SkyDefinition
{
    private static readonly ImmutableArray<string> TypeNames = ["void", "sky", "envbox", "sprite", "fogcolor", "lightstate", "box"];

    private SkyDefinition(SkyLayer[] layers) => Layers = layers;

    /// <summary>Layers in file order. The renderer sorts what it draws by the keys' priority.</summary>
    public IReadOnlyList<SkyLayer> Layers { get; }

    public static SkyDefinition Load(string path) => Read(RegistryText.Load(path));

    /// <exception cref="InvalidDataException">There is no <c>*skytrack</c>.</exception>
    public static SkyDefinition Read(RegistryNode root)
    {
        var track = root.Find("skytrack") ?? throw new InvalidDataException("The registry holds no skytrack.");
        var layers = track.FindAll("skylayer")
            .Select(layer => new SkyLayer(ParseType(layer.GetValue("type")), [.. layer.FindAll("key").Select(ParseKey)]))
            .ToArray();
        return new SkyDefinition(layers);
    }

    private static SkyLayerType ParseType(string? name)
    {
        var index = SurfaceText.IndexOfName(TypeNames, name?.Trim());
        return index < 0 ? SkyLayerType.Void : (SkyLayerType)index;
    }

    // Defaults of the key constructor (100771C0): duration 1, colours 0xFFFFFFFF, depth fog scale 1.
    private static SkyLayerKey ParseKey(RegistryNode key)
    {
        var parameters = Floats(key.GetValue("params"), 4);
        var position = Floats(key.GetValue("pos"), 3);
        return new SkyLayerKey(
            (int)Integer(key.GetValue("flags"), 0),
            Float(key.GetValue("duration"), 1f),
            key.GetValue("surface") ?? "",
            Integer(key.GetValue("color"), uint.MaxValue),
            Integer(key.GetValue("color2"), uint.MaxValue),
            Integer(key.GetValue("color3"), uint.MaxValue),
            Integer(key.GetValue("color4"), uint.MaxValue),
            new Vector3(position[0], position[1], position[2]),
            new Vector4(parameters[0], parameters[1], parameters[2], parameters[3]),
            Float(key.GetValue("depthfogscale"), 1f),
            Float(key.GetValue("priority"), 0f));
    }

    /// <summary>"0xAARRGGBB" or a decimal number.</summary>
    public static uint Integer(string? text, uint fallback)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return fallback;
        }

        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return uint.TryParse(trimmed.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : fallback;
        }

        return long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? unchecked((uint)value) : fallback;
    }

    /// <summary>A number the way the engine's string-to-float reads it: a trailing 'f' is ignored.</summary>
    public static float Float(string? text, float fallback)
    {
        var trimmed = text?.Trim().TrimEnd('f', 'F');
        return float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    /// <summary>Comma-separated numbers; missing ones are 0 (the engine always reads the full count).</summary>
    public static float[] Floats(string? text, int count)
    {
        var values = new float[count];
        var parts = (text ?? "").Split(',');
        for (var i = 0; i < count && i < parts.Length; i++)
        {
            values[i] = Float(parts[i], 0f);
        }

        return values;
    }
}
