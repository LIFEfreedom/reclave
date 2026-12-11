using System.Collections.Immutable;
using System.Globalization;
using Reclave.Formats.Registry;

namespace Reclave.Formats.Surfaces;

/// <summary>
/// Builds surfaces from their text form (.xtx, see <see cref="EntityText"/>): blocks with
/// <c>"CLASSNAME" "SURFACE"</c> hold surface keys and <c>TLAYER</c> blocks. A value split by
/// <c>;</c> gives one part per keyframe; a keyframe without its own part keeps the previous one.
/// Keywords and defaults follow MXR.dll: surface keys 100341E0, layer keys 10038040, operations
/// 100379B0, keyframe split 10036E10.
/// </summary>
public static class SurfaceText
{
    private static readonly ImmutableArray<string> SurfaceFlagNames =
    [
        "lighting", "transparent", "invisible", "reflection", "delete", "needdiffuse", "needspecular", "neednormals",
        "nocull", "sky", "nodynamiclight", "nowallmark", "nolightmap", "", "", "", "needreflectionmap", "needrefractionmap",
        "nofog", "subdivision", "needtangents", "", "", "keepallversions",
    ];

    private static readonly ImmutableArray<string> LayerFlagNames =
    [
        "mappingscale", "lighting", "detail", "nozwrite", "alphacompare", "omni", "", "diralpha", "specular", "pow2",
        "pow4", "pow8", "pow16", "transparent", "group", "invisible", "nofog", "forcefogblack", "forcefogcolor",
        "forcefogalpha", "bump", "mappingreference", "", "nocolorwrite", "noalphawrite",
    ];

    private static readonly ImmutableArray<string> RasterModeNames =
        ["replace", "alphablend", "lightmapblend", "mul", "add", "alphaadd", "alphamul", "mul2", "muladd", "one_alpha", "one_invalpha", "destalphablend"];

    private static readonly ImmutableArray<string> TextureEnvironmentNames = ["mul", "blend", "decal", "add", "sub"];

    private static readonly ImmutableArray<string> CompareNames = ["", "never", "less", "equal", "lessequal", "greater", "notequal", "greaterequal", "always"];

    private static readonly ImmutableArray<string> MappingNames = ["texcoord", "", "env", "warp", "", "", "env2", "proj"];

    private static readonly ImmutableArray<string> ComponentNames = ["x", "y", "z", "nx", "ny", "nz", "u", "v", "w", "b", "g", "r", "a", "attrib"];

    public static Surface[] Load(string path) => Read(EntityText.Load(path));

    /// <summary>Every SURFACE block under <paramref name="root"/>, depth first.</summary>
    public static Surface[] Read(RegistryNode root)
    {
        var surfaces = new List<Surface>();
        Collect(root, surfaces);
        return [.. surfaces];
    }

    private static void Collect(RegistryNode block, List<Surface> surfaces)
    {
        foreach (var child in block.FindAll(""))
        {
            if (string.Equals(child.GetValue("CLASSNAME"), "SURFACE", StringComparison.OrdinalIgnoreCase))
            {
                surfaces.Add(ReadSurface(child));
            }
            else
            {
                Collect(child, surfaces);
            }
        }
    }

    private static Surface ReadSurface(RegistryNode block)
    {
        var layerBlocks = block.FindAll("")
            .Where(child => child.GetValue("CLASSNAME") is { } name &&
                (name.Equals("TLAYER", StringComparison.OrdinalIgnoreCase) || name.Equals("BLAYER", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        var frameCount = Math.Max(1, block.Children.Concat(layerBlocks.SelectMany(layer => layer.Children))
            .Where(pair => pair.Key.Length > 0)
            .Select(pair => pair.Value.AsSpan().Count(';') + 1)
            .DefaultIfEmpty(1)
            .Max());

        // ReviewV9 F9-5: one value of many parts made every layer as many keyframes, and every
        // keyframe split every value again (an .xtx of 80 KB, 48 s). The keyframes are held to the
        // binary form's 4096 and, with the layers, to MaxLayerFrames (the game's surfaces have at
        // most 14 keyframes of 14 layers); each value is split once.
        if (frameCount > MaxFrames || (long)frameCount * Math.Max(1, layerBlocks.Length) > MaxLayerFrames)
        {
            throw new InvalidDataException($"Surface '{block.GetValue("NAME")}': {frameCount} keyframes of {layerBlocks.Length} layers.");
        }

        // ReviewV10 F-1: the operations are held like the layers, and a part is parsed once for all its
        // keyframes: one long value over 4096 keyframes took 4.5 s and 596 MB.
        var layers = layerBlocks.Select(layer => new LayerParts(layer)).ToArray();
        var operations = layers.Sum(layer => layer.OperatorCount);
        if ((long)frameCount * operations > MaxLayerFrames)
        {
            throw new InvalidDataException($"Surface '{block.GetValue("NAME")}': {frameCount} keyframes of {operations} operations.");
        }

        var durations = Parts(block.GetValue("DURATION"));
        var frames = new SurfaceKeyFrame[frameCount];
        var medium = new MediumDescription(0, 0, 0, 0, 0, default, default, default, 0, default, 0, 0, 0, 0, 0, 0);
        for (var k = 0; k < frameCount; k++)
        {
            var duration = durations.Length == 0 ? 0.1f : Number(Part(durations, k), 0.1f);
            frames[k] = new SurfaceKeyFrame(duration, new(1, 0), "", 1, 0, 0, [0, 0, 0, 0], [0, 0, 0, 0], medium, [.. layers.Select(layer => ReadLayer(layer, k))]);
        }

        var repeat = (block.GetValue("REPEAT") ?? "").Split(',');
        var repeatStart = repeat.Length > 0 ? (int)Integer(repeat[0], 0) : 0;
        var repeatEnd = repeat.Length > 1 ? (int)Integer(repeat[1], (uint)Math.Max(0, frameCount - 1)) : frameCount - 1;
        var keys = block.Children
            .Where(pair => pair.Key.StartsWith("OGR", StringComparison.OrdinalIgnoreCase) || pair.Key.Equals("XR_PARSE", StringComparison.OrdinalIgnoreCase))
            .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase);
        return new Surface(
            block.GetValue("NAME") ?? "",
            (SurfaceFlags)Flags(block.GetValue("FLAGS"), SurfaceFlagNames),
            block.GetValue("NODENAME") ?? "",
            Integer(block.GetValue("CONTROLLER"), 0),
            Integer(block.GetValue("OCCLUSIONMASK"), 0),
            Number(block.GetValue("DRAWORDER"), 0),
            (int)Flags(block.GetValue("OPTIONS"), ["simple0", "simple1", "simple2", "simple3", "hq0", "hq1", "hq2", "hq3"]),
            (int)Flags(block.GetValue("REQUIREMENTS"), ["dualtex", "trippletex", "quadtex"]),
            Integer(block.GetValue("SMOOTHGROUP"), 0),
            Number(block.GetValue("SMOOTHANGLE"), 30),
            [new SurfaceSequence(repeatStart, repeatEnd, 0, 0, frames)],
            keys,
            null);
    }

    private const int MaxFrames = 4096;

    private const int MaxLayerFrames = 65536;

    // The binary form's limits of a layer (SurfaceBinary).
    private const int MaxOperations = 256;

    private const int MaxParameters = 256;

    // A value split into its keyframe parts once (F9-5), and each part parsed once (ReviewV10 F-1).
    private sealed class ValueParts<T>(string? value, Func<string?, T> parse)
    {
        private readonly string[]? _parts = value?.Split(';');
        private int _index = -1;
        private T _parsed = default!;

        public T At(int frame)
        {
            var index = _parts is null ? 0 : Math.Min(frame, _parts.Length - 1);
            if (index != _index)
            {
                _parsed = parse(_parts?[index]);
                _index = index;
            }

            return _parsed;
        }
    }

    private sealed class LayerParts
    {
        private readonly ValueParts<LayerOperation>[] _operators;
        private readonly ValueParts<LayerOperation?> _scale, _offset;

        public LayerParts(RegistryNode block)
        {
            _operators = [.. block.Children.Where(pair => pair.Key.StartsWith("OPERATOR", StringComparison.OrdinalIgnoreCase))
                .Select(pair => new ValueParts<LayerOperation>(pair.Value, part => ParseOperation(part!)))];
            if (_operators.Length > MaxOperations)
            {
                throw new InvalidDataException($"Layer '{block.GetValue("TEXTURE")}' has {_operators.Length} operations.");
            }

            _scale = new(block.GetValue("SCALE"), part => Pair(part, "Scale", 1));
            _offset = new(block.GetValue("OFFSET"), part => Pair(part, "Offset", 0));
            Texture = new(block.GetValue("TEXTURE"), part => part ?? "");
            LayerFlags = new(block.GetValue("FLAGS"), part => (LayerFlags)Flags(part, LayerFlagNames));
            Mapping = new(block.GetValue("MAPPING"), part => (LayerMapping)Choice(part, MappingNames, 0));
            RasterMode = new(block.GetValue("RASTERMODE"), part => (RasterMode)Choice(part, RasterModeNames, 0));
            LayerColor = new(block.GetValue("COLOR"), part => part is null ? 0xFFFFFFFF : Color(part));
            TexCoord = new(block.GetValue("TEXCOORD"), part => (int)Integer(part, 0));
            Environment = new(block.GetValue("TEXENV"), part => (TextureEnvironment)Choice(part, TextureEnvironmentNames, 0));
            Depth = new(block.GetValue("ZFUNC"), part => (CompareFunction)Choice(part, CompareNames, (int)CompareFunction.LessEqual));
            Alpha = new(block.GetValue("ALPHAFUNC"), part => (CompareFunction)Choice(part, CompareNames, (int)CompareFunction.GreaterEqual));
            AlphaReference = new(block.GetValue("ALPHAREF") ?? block.GetValue("PARAM3"), part => (int)Integer(part, 128));
        }

        public int OperatorCount => _operators.Length;

        public ValueParts<string> Texture { get; }

        public ValueParts<LayerFlags> LayerFlags { get; }

        public ValueParts<LayerMapping> Mapping { get; }

        public ValueParts<RasterMode> RasterMode { get; }

        public ValueParts<uint> LayerColor { get; }

        public ValueParts<int> TexCoord { get; }

        public ValueParts<TextureEnvironment> Environment { get; }

        public ValueParts<CompareFunction> Depth { get; }

        public ValueParts<CompareFunction> Alpha { get; }

        public ValueParts<int> AlphaReference { get; }

        public List<LayerOperation> Operations(int frame)
        {
            var operations = _operators.Select(parts => parts.At(frame)).ToList();
            if (Mapping.At(frame) == LayerMapping.Env)
            {
                operations.Add(ParseOperation("GenEnv u+v"));
            }
            else if (Mapping.At(frame) == LayerMapping.Env2)
            {
                operations.Add(ParseOperation("GenEnv2 u+v"));
            }

            if (_scale.At(frame) is { } scale)
            {
                operations.Add(scale);
            }

            if (_offset.At(frame) is { } offset)
            {
                operations.Add(offset);
            }

            return operations;
        }

        // "u,v", of which v may be absent; nothing when both are the neutral value.
        private static LayerOperation? Pair(string? text, string name, float neutral)
        {
            var parts = (text ?? "").Split(',');
            var (u, v) = (Number(parts[0], neutral), parts.Length > 1 ? Number(parts[1], neutral) : neutral);
            return u != neutral || v != neutral ? new LayerOperation(0, 0, UvMask, name, [u, v]) : null;
        }
    }

    private static SurfaceLayer ReadLayer(LayerParts layer, int frame) => new(
        layer.Texture.At(frame),
        layer.LayerFlags.At(frame),
        layer.Mapping.At(frame),
        layer.RasterMode.At(frame),
        layer.LayerColor.At(frame),
        layer.TexCoord.At(frame),
        0,
        layer.Environment.At(frame),
        layer.Depth.At(frame),
        layer.Alpha.At(frame),
        layer.AlphaReference.At(frame),
        layer.Operations(frame));

    private const int UvMask = (1 << 6) | (1 << 7);

    /// <summary>"name components, p0, p1, ..." with components such as u+v (100379B0).</summary>
    public static LayerOperation ParseOperation(string text)
    {
        var rest = text.Trim();
        var name = Take(ref rest, " ,");
        var components = 0;
        foreach (var component in Take(ref rest, " ,").Split(['_', '+'], StringSplitOptions.RemoveEmptyEntries))
        {
            var index = IndexOfName(ComponentNames, component.Trim());
            components |= index < 0 ? 0 : 1 << index;
        }

        var parameters = new List<float>();
        while (rest.Length > 0)
        {
            if (parameters.Count == MaxParameters)
            {
                throw new InvalidDataException($"Layer operation '{name}' has more than {MaxParameters} parameters.");
            }

            parameters.Add(Number(Take(ref rest, " ,"), 0));
        }

        return new LayerOperation(0, 0, components, name.Length > 15 ? name[..15] : name, parameters);
    }

    // Like the engine's GetStrSep: the text up to the first separator; empty pieces are skipped.
    private static string Take(ref string rest, string separators)
    {
        rest = rest.TrimStart(separators.ToCharArray());
        var end = rest.IndexOfAny(separators.ToCharArray());
        var piece = end < 0 ? rest : rest[..end];
        rest = end < 0 ? "" : rest[(end + 1)..];
        return piece;
    }

    private static string[] Parts(string? value) => value is null ? [] : value.Split(';');

    private static string Part(string[] parts, int frame) => parts.Length == 0 ? "" : parts[Math.Min(frame, parts.Length - 1)];

    /// <summary>Index of this keyword in an engine name table, or -1 when it is not one.</summary>
    internal static int IndexOfName(ImmutableArray<string> names, string? word)
    {
        for (var index = 0; index < names.Length; index++)
        {
            if (names[index].Length > 0 && names[index].Equals(word, StringComparison.OrdinalIgnoreCase)) { return index; }
        }

        return -1;
    }

    /// <summary>Keywords joined by '+' (or a number), each setting the bit of its index.</summary>
    private static uint Flags(string? text, ImmutableArray<string> names)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return 0;
        }

        if (char.IsAsciiDigit(trimmed[0]))
        {
            return Integer(trimmed, 0);
        }

        uint flags = 0;
        foreach (var word in trimmed.Split(['+', '|', ',', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            var index = IndexOfName(names, word);
            flags |= index < 0 ? 0 : 1u << index;
        }

        return flags;
    }

    private static int Choice(string? text, ImmutableArray<string> names, int fallback)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return fallback;
        }

        if (char.IsAsciiDigit(trimmed[0]))
        {
            return (int)Integer(trimmed, unchecked((uint)fallback));
        }

        var index = IndexOfName(names, trimmed);
        return index < 0 ? fallback : index;
    }

    private static uint Color(string text)
    {
        var trimmed = text.Trim();
        if (TryHex(trimmed, out var hex))
        {
            return hex;
        }

        // ReviewV5 #265 (F5-6): the F4-4 saturation template - a negative value wraps
        // (detour through long: .NET float-to-uint saturates it to 0). ReviewV6 #288
        // (F6-3): this is NOT the original's decimal COLOR - MXR reads up to four
        // atof numbers (one value copies into every channel, then truncation and
        // signed saturation); no decimal COLOR occurs in the game's .xtx files (all
        // are hexadecimal), so the remake's packed-number reading stands as its own.
        var number = Number(trimmed, uint.MaxValue);
        return number < 0 ? unchecked((uint)(long)number) : unchecked((uint)number);
    }

    /// <summary>Integer keys (FLAGS, CONTROLLER, ALPHAREF, ...): hex, signed decimal, or float truncated (negative floats wrap, as pre-#117).</summary>
    private static uint Integer(string? text, uint fallback)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return fallback;
        }

        if (TryHex(trimmed, out var hex))
        {
            return hex;
        }

        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var signed))
        {
            return unchecked((uint)signed);
        }

        // Pre-#117 behavior for the rest ("64.0" reads 64): parse as a float and truncate.
        // A negative float wraps (detour through long: .NET 9+ float-to-uint saturates it to 0);
        // non-negative values keep the saturating conversion, so a large fallback
        // (uint.MaxValue, read back from its float rounding) still reads back intact.
        var number = Number(trimmed, fallback);
        return number < 0 ? unchecked((uint)(long)number) : unchecked((uint)number);
    }

    private static bool TryHex(string trimmed, out uint hex)
    {
        hex = 0;
        return trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            uint.TryParse(trimmed.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hex);
    }

    private static float Number(string? text, float fallback)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return fallback;
        }

        // Hex first: a float 'f' suffix must never eat hex digits ("0xFF" is 255, not the fallback).
        if (TryHex(trimmed, out var hex))
        {
            return hex;
        }

        var unSuffixed = trimmed.TrimEnd('f', 'F');
        return float.TryParse(unSuffixed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }
}
