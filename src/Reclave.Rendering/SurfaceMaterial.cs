using System.Globalization;
using System.Runtime.InteropServices;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using CompareFunction = Reclave.Formats.Surfaces.CompareFunction;
using GfxBlend = Microsoft.Xna.Framework.Graphics.Blend;

namespace Reclave.Rendering;

/// <summary>One draw of a surface: up to two texture units and the render states of the pass's last layer.</summary>
public readonly record struct MaterialPass(
    TextureUnit Unit0,
    TextureUnit? Unit1,
    BlendState Blend,
    DepthStencilState Depth,
    float AlphaReference,
    Vector4 Color,
    bool Lighting,
    bool Fog,
    bool BlackFog,
    bool Specular = false,
    ReadOnlyMemory<SurfaceWave> Waves = default,
    MaterialProgram Program = MaterialProgram.Layers,
    Vector2 ProgramParameters = default,
    TextureCube? Normalization = null,
    BlendState? FadeBlend = null,
    CompareFunction AlphaFunction = CompareFunction.Always)
{
    public bool ReplacesColor => Blend.ColorSourceBlend == GfxBlend.One && Blend.ColorDestinationBlend == GfxBlend.Zero;
}

/// <summary>
/// What a model's animation state gives its surfaces (MXR.dll 10069C60 and the triangle mesh alike):
/// a surface with CONTROLLER 0 runs sequence <see cref="Anim0"/> at <see cref="Time0"/>, any other
/// controller sequence <see cref="Anim1"/> at <see cref="Time1"/>; a sequence past the last is the
/// last, a negative one the first (10031860).
/// </summary>
public readonly record struct SurfaceClock(float Time0, float Time1, short Anim0, short Anim1)
{
    /// <summary>One time for both controllers and sequence 0: the view's clock (the world, the HUD).</summary>
    public static SurfaceClock Of(float time) => new(time, time, 0, 0);

    public static SurfaceClock Of(in ModelAnimation animation) => new(animation.Time0, animation.Time1, animation.Anim0, animation.Anim1);

    /// <summary>The time and the sequence index for <paramref name="surface"/>; the surface needs one sequence or more.</summary>
    public (float Time, int Sequence) For(Surface surface)
    {
        var second = surface.Controller != 0;
        var sequence = Math.Clamp((int)(second ? Anim1 : Anim0), 0, Math.Max(0, surface.Sequences.Count - 1));
        return (second ? Time1 : Time0, sequence);
    }
}

/// <summary>
/// A surface as the viewer draws it, following CXW_Surface rendering in MXR.dll: the version of the
/// chain the engine would pick (100317D0), the keyframe at a time with colours and operator
/// parameters interpolated (10031360), and one pass per layer or layer group (100DCF30).
/// </summary>
public sealed class SurfaceMaterial
{
    // dualtex + GenReflection + NV20; дополнительные grouped-стадии пока не объявляются.
    public const int Capabilities = 0x31;

    // XR_SURFOPTIONS default: hq0.
    private const int Options = 0x10;

    private readonly TextureCache _textures;
    private readonly Texture2D _white;
    private readonly MaterialStateCache _states;
    private readonly Surface _source;
    private readonly SceneSettings? _settings;
    private readonly Texture2D? _textureMap;
    private readonly int _capabilities;
    private Surface _surface;
    private int _surfaceOptions;
    private Vector2 _referenceSize;

    // What Passes reuses from call to call, so a frame draws without allocating: the passes it
    // returns, the layers of a group, operator parameters, and the start times of the keyframes.
    private readonly List<MaterialPass> _passes = [];
    private readonly List<(SurfaceLayer Layer, SurfaceLayer? Next)> _group = [];
    private float[][] _starts = [];
    private float[] _parameters = new float[16];
    private SurfaceWave[] _waves = [];
    private int _waveCount;
    private bool _available;

    /// <summary>Запас для отсечения во всех версиях материала.</summary>
    public float WavePadding { get; }
    public bool HasWave { get; }
    public bool NeedsTangents { get; }

    public SurfaceMaterial(Surface surface, TextureCache textures, Texture2D white, MaterialStateCache states, SceneSettings? settings = null,
        Texture2D? textureMap = null, int capabilities = Capabilities)
    {
        _textures = textures;
        _white = white;
        _states = states;
        _source = surface;
        NeedsTangents = surface.Versions().Any(version => (version.Flags & SurfaceFlags.NeedTangents) != 0);
        WavePadding = SurfaceWave.Padding(surface);
        HasWave = surface.Versions().SelectMany(version => version.Sequences).SelectMany(sequence => sequence.KeyFrames)
            .SelectMany(frame => frame.Layers).SelectMany(layer => layer.Operations).Any(SurfaceWave.IsWave);
        _surface = surface;
        _settings = settings;
        _textureMap = textureMap;
        _capabilities = capabilities;
        _surfaceOptions = ~(settings?.SurfaceOptions ?? Options);
        UpdateVersion();
    }

    private void UpdateVersion()
    {
        var options = _settings?.SurfaceOptions ?? Options;
        if (_surfaceOptions == options) { return; }
        _surfaceOptions = options;
        _surface = _source.SelectVersion(options, _capabilities, Available);
        _available = Available(_surface);
        _starts = [.. _surface.Sequences.Select(Starts)];
        _waves = new SurfaceWave[_surface.Sequences.SelectMany(sequence => sequence.KeyFrames)
            .Select(frame => frame.Layers.Sum(layer => layer.Operations.Count(SurfaceWave.IsWave))).DefaultIfEmpty().Max()];
        // MXR100334D0: размер координат в текселях принадлежит исходной поверхности,
        // а не выбранной для отрисовки версии (у noblood-версии может вовсе не быть слоёв).
        var layers = _source.Sequences.Count > 0 && _source.Sequences[0].KeyFrames.Count > 0
            ? _source.Sequences[0].KeyFrames[0].Layers
            : [];
        var reference = layers.FirstOrDefault(layer => (layer.Flags & LayerFlags.MappingReference) != 0)
            ?? layers.FirstOrDefault(layer => layer.Texture.Length > 0 && !layer.Texture.StartsWith('$'));
        if (reference is not null) { _textures.Get(reference.Texture); }
        _referenceSize = reference is not null && _textures.OriginalSize(reference.Texture) is { } size
            ? new Vector2(size.X, size.Y) : new Vector2(256);
    }

    private bool Available(Surface surface)
    {
        foreach (var sequence in surface.Sequences)
        foreach (var frame in sequence.KeyFrames)
        for (var index = 0; index < frame.Layers.Count; index++)
        {
            var layer = frame.Layers[index];
            // MXR100DCF30: специальные карты принадлежат вызову модели, а не белой текстуре.
            // В поставляемых материалах reflection/refraction aliases отсутствуют.
            if (layer.Texture.StartsWith("$REFLECTIONMAP", StringComparison.OrdinalIgnoreCase)
                || layer.Texture.StartsWith("$REFRACTIONMAP", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var operation in layer.Operations)
            {
                if (operation.Kind != 0) continue;
                if (operation.Name.StartsWith("nv20_", StringComparison.OrdinalIgnoreCase)
                    && !operation.Name.Equals("nv20_genenv", StringComparison.OrdinalIgnoreCase)
                    && !operation.Name.Equals("nv20_fresnel", StringComparison.OrdinalIgnoreCase)) return false;
                if (operation.Name.Equals("nv20_fresnel", StringComparison.OrdinalIgnoreCase)
                    && !_textures.IsCubeMap("SPECIAL_NORMALIZE0")) return false;
                if (operation.Name.Equals("nv20_genenv", StringComparison.OrdinalIgnoreCase))
                {
                    if (index == 0 || (frame.Layers[index - 1].Flags & LayerFlags.Group) == 0
                        || !_textures.IsCubeMap(frame.Layers[index - 1].Texture)) return false;
                }
                if (operation.Name.Equals("genreflection", StringComparison.OrdinalIgnoreCase)
                    && !_textures.IsCubeMap(layer.Texture)) return false;
            }
        }
        return true;
    }

    public Surface Surface { get { UpdateVersion(); return _surface; } }

    public string Name => Surface.Name;

    /// <summary>
    /// Never drawn: the invisible flag, or a tool surface such as *NODRAW. Sky surfaces (SKY1, SKYAIR)
    /// are invisible too, yet still mark where the sky shows (<see cref="IsSky"/>).
    /// </summary>
    public bool Hidden => ((Surface.Flags & SurfaceFlags.Invisible) != 0 || Surface.IsTool) && !IsSky;

    /// <summary>Marks where the sky shows; the sky itself is drawn by the sky model.</summary>
    public bool IsSky => (Surface.Flags & SurfaceFlags.Sky) != 0;

    /// <summary>Goes to the translucent queue, drawn back to front after everything opaque.</summary>
    public bool Transparent => (Surface.Flags & SurfaceFlags.Transparent) != 0;

    public bool NoCull => (Surface.Flags & SurfaceFlags.NoCull) != 0;

    /// <summary>Size of the texture that texel coordinates of faces are measured in (100334D0).</summary>
    public Vector2 ReferenceSize { get { UpdateVersion(); return _referenceSize; } }

    /// <summary>
    /// DRAWORDER of the surface (+36, MXR.dll 10039E10): a procedural model's draw priority grows by a
    /// thousandth of it (GameClasses.dll 1011E060).
    /// </summary>
    public float DrawOrder => Surface.DrawOrder;

    /// <summary>
    /// What a procedural model draws with when it names a texture and a raster mode instead of a surface
    /// (Fire's INFERNO0 in mode 5, Smoke's SMOKE01 in mode 1): CRC_Attributes::SetDefault (MSystem.dll
    /// 1002AE80) with the texture in unit 0 and the raster mode — depth test less-or-equal, no alpha
    /// test, white — and the depth write the model leaves (attribute flag 4, D3DRS_ZWRITEENABLE in
    /// RndrD3D8.dll 10026280). Both sides are drawn; the depth fog is the view's, black for the adding
    /// modes (MXR.dll 1003D2C0).
    /// </summary>
    public static SurfaceMaterial FromTexture(string texture, RasterMode mode, bool depthWrite, TextureCache textures, Texture2D white, MaterialStateCache states,
        SceneSettings? settings = null)
    {
        var layer = new SurfaceLayer(
            texture,
            (depthWrite ? LayerFlags.None : LayerFlags.NoZWrite) | LayerFlags.MappingReference,
            LayerMapping.TexCoord,
            mode,
            0xFFFFFFFF,
            0,
            0,
            TextureEnvironment.Mul,
            CompareFunction.LessEqual,
            CompareFunction.None,
            0,
            []);
        var frame = new SurfaceKeyFrame(0, default, "", 0, 0, 0, [], [], MediumDescription.DefaultAir, [layer]);
        var surface = new Surface(
            string.Create(CultureInfo.InvariantCulture, $"{texture}#{(int)mode}{(depthWrite ? "" : "z")}"),
            SurfaceFlags.NoCull | SurfaceFlags.Transparent,
            "",
            0,
            0,
            0,
            Options,
            0,
            0,
            0,
            [new SurfaceSequence(0, 0, 0, 0, [frame])],
            new Dictionary<string, string>(),
            null);
        return new SurfaceMaterial(surface, textures, white, states, settings);
    }

    /// <summary>
    /// The passes at <paramref name="time"/> seconds; <paramref name="texelScale"/> turns vertex texels
    /// into UVs. The span is the material's own list, filled anew by the next call: draw it at once.
    /// </summary>
    public ReadOnlySpan<MaterialPass> Passes(float time, Vector2 texelScale) => Passes(SurfaceClock.Of(time), texelScale);

    /// <summary>
    /// The passes by a model's animation state (<see cref="SurfaceClock"/>): the sequence and the time
    /// its CONTROLLER picks (MXR.dll 10031860).
    /// </summary>
    public ReadOnlySpan<MaterialPass> Passes(SurfaceClock clock, Vector2 texelScale)
    {
        _passes.Clear();
        _waveCount = 0;
        var surface = Surface;
        var (time, sequence) = clock.For(surface);
        if (Hidden || !_available || surface.Sequences.Count == 0 || surface.Sequences[sequence].KeyFrames.Count == 0)
        {
            return [];
        }

        var (frame, next, blend) = FrameAt(surface.Sequences[sequence], _starts[sequence], time);
        var layers = frame.Layers;
        var group = _group;
        group.Clear();
        for (var i = 0; i < layers.Count; i++)
        {
            var nextLayer = next is not null && i < next.Layers.Count ? next.Layers[i] : null;
            group.Add((layers[i], nextLayer));
            if ((layers[i].Flags & LayerFlags.Group) != 0 && i + 1 < layers.Count)
            {
                continue;
            }

            if (!AnyInvisible(group))
            {
                _passes.Add(BuildPass(group, blend, time, texelScale));
            }

            group.Clear();
        }

        return CollectionsMarshal.AsSpan(_passes);
    }

    private static bool AnyInvisible(List<(SurfaceLayer Layer, SurfaceLayer? Next)> group)
    {
        foreach (var item in group)
        {
            if ((item.Layer.Flags & LayerFlags.Invisible) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyLighting(List<(SurfaceLayer Layer, SurfaceLayer? Next)> group)
    {
        foreach (var item in group)
        {
            if ((item.Layer.Flags & LayerFlags.Lighting) != 0 || item.Layer.Texture.Equals("$LIGHTMAP", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private MaterialPass BuildPass(List<(SurfaceLayer Layer, SurfaceLayer? Next)> group, float blend, float time, Vector2 texelScale)
    {
        var (last, lastNext) = group[^1];
        var unit0 = Unit(last, lastNext, blend, time, texelScale);
        TextureUnit? unit1 = group.Count > 1 ? Unit(group[^2].Layer, group[^2].Next, blend, time, texelScale) : null;
        var color = Lerp(last.Color, lastNext?.Color ?? last.Color, blend);
        var program = MaterialProgram.Layers;
        var programParameters = Vector2.Zero;
        TextureCube? normalization = null;
        for (var i = 0; i < last.Operations.Count; i++)
        {
            var operation = last.Operations[i];
            if (operation.Kind != 0) continue;
            var parameters = Parameters(operation, lastNext is not null && i < lastNext.Operations.Count ? lastNext.Operations[i] : null, blend);
            if (operation.Name.Equals("nv20_genenv", StringComparison.OrdinalIgnoreCase))
            {
                program = MaterialProgram.BumpEnvironment;
                programParameters.X = P(parameters, 0, 0.1f);
            }
            else if (operation.Name.Equals("nv20_fresnel", StringComparison.OrdinalIgnoreCase))
            {
                program = MaterialProgram.Fresnel;
                programParameters = new Vector2(FresnelConstant(P(parameters, 0, 1)), FresnelConstant(P(parameters, 1, 0)));
                normalization = _textures.GetCube("SPECIAL_NORMALIZE0");
            }
        }
        var alphaFunction = (last.Flags & LayerFlags.AlphaCompare) != 0 ? last.AlphaFunction : CompareFunction.Always;
        var alphaReference = InterpolateAlphaReference(last.AlphaReference, lastNext?.AlphaReference ?? last.AlphaReference, blend) / 255f;
        var fog = (Surface.Flags & SurfaceFlags.NoFog) == 0 && (last.Flags & LayerFlags.NoFog) == 0;
        var blackFog = (last.Flags & LayerFlags.ForceFogBlack) != 0 || last.RasterMode is RasterMode.Add or RasterMode.AlphaAdd or RasterMode.MulAdd;
        var firstWave = _waveCount;
        // 10029BC0 читает позиции/нормали из рабочего VB: Wave применяются по порядку.
        // 100DCF30 копирует исходный VB заново для следующего независимого прохода.
        foreach (var (layer, next) in group)
        for (var i = 0; i < layer.Operations.Count; i++)
        {
            if (SurfaceWave.IsWave(layer.Operations[i]))
                _waves[_waveCount++] = SurfaceWave.From(layer.Operations[i], next is not null && i < next.Operations.Count ? next.Operations[i] : null, blend, time);
        }
        return new MaterialPass(
            unit0,
            unit1,
            _states.GetBlendState(last),
            _states.DepthState(last),
            alphaReference,
            color,
            AnyLighting(group),
            fog,
            blackFog,
            (last.Flags & LayerFlags.Specular) != 0,
            _waves.AsMemory(firstWave, _waveCount - firstWave), program, programParameters, normalization,
            _states.GetBlendState(last, RasterMode.AlphaBlend), alphaFunction);
    }

    // The layer's texture and UV transform: texels scaled to UVs, then the operators in order
    // (row vectors, M = M0·M1·..., MXR.dll 10028F80); a GenEnv2 operator replaces the UVs.
    private TextureUnit Unit(SurfaceLayer layer, SurfaceLayer? next, float blend, float time, Vector2 texelScale)
    {
        var cube = layer.Texture.StartsWith('$') ? null : _textures.GetCube(layer.Texture);
        var texture = layer.Texture.Equals("$TEXTUREMAP0", StringComparison.OrdinalIgnoreCase) ? _textureMap ?? _white
            : layer.Texture.StartsWith('$') || cube is not null ? _white : _textures.Get(layer.Texture) ?? _textures.Default ?? _white;
        var matrix = Matrix.CreateScale(texelScale.X, texelScale.Y, 1);
        var generated = layer.Mapping is LayerMapping.Env or LayerMapping.Env2;
        var coordinates = generated ? MaterialCoordinates.Environment2 : MaterialCoordinates.Texel;
        for (var i = 0; i < layer.Operations.Count; i++)
        {
            var operation = layer.Operations[i];
            if (operation.Kind != 0)
            {
                continue;
            }

            ReadOnlySpan<float> parameters = Parameters(operation, next is not null && i < next.Operations.Count ? next.Operations[i] : null, blend);
            // ReviewV2 №151: ToUpperInvariant аллоцировал строку на операцию каждого кадра.
            var name = operation.Name;
            if (name.Equals("GENENV", StringComparison.OrdinalIgnoreCase) || name.Equals("GENENV2", StringComparison.OrdinalIgnoreCase))
            {
                coordinates = MaterialCoordinates.Environment2;
                generated = true;
                matrix = Matrix.Identity;
            }
            else if (name.Equals("GENREFLECTION", StringComparison.OrdinalIgnoreCase))
            {
                coordinates = MaterialCoordinates.Reflection;
                generated = true;
                matrix = Matrix.Identity;
            }
            else if (name.Equals("SCALE", StringComparison.OrdinalIgnoreCase))
            {
                var scale = UvParameters(operation.Components, parameters, 1f);
                matrix *= Matrix.CreateScale(scale.X, scale.Y, 1);
            }
            else if (name.Equals("OFFSET", StringComparison.OrdinalIgnoreCase))
            {
                var offset = UvParameters(operation.Components, parameters, 0f);
                matrix *= Matrix.CreateTranslation(offset.X, offset.Y, 0);
            }
            else if (name.Equals("SCROLL", StringComparison.OrdinalIgnoreCase))
            {
                matrix *= Matrix.CreateTranslation(Scroll(operation.Components, parameters, time));
            }
            else if (name.Equals("ROTATE", StringComparison.OrdinalIgnoreCase))
            {
                matrix *= Rotation(parameters, time);
            }
            else if (name.Equals("TEXTUREANIM", StringComparison.OrdinalIgnoreCase))
            {
                texture = AnimatedTexture(layer.Texture, parameters, time) ?? texture;
            }
        }

        return new TextureUnit(texture, matrix, generated && !layer.Texture.StartsWith('$'), layer.TextureEnvironment == TextureEnvironment.Decal,
            cube, coordinates);
    }

    // MXR1002C790: float(p*127), FISTP при 0x027F (ближайшее чётное), предел 255, byte-канал.
    internal static float FresnelConstant(float value) => unchecked((byte)Math.Min(255, X87.Fistp(value * 127f))) / 255f;

    // MXR1003AE50: FISTP(blend*255), SAR 8 произведения и byte-сумма.
    internal static byte InterpolateAlphaReference(int from, int to, float blend) =>
        unchecked((byte)(from + ((X87.Fistp(blend * 255f) * (to - from)) >> 8)));

    private Texture2D? AnimatedTexture(string name, ReadOnlySpan<float> parameters, float time)
    {
        var count = Math.Max(1, parameters.Length > 0 ? (int)parameters[0] : 1);
        var period = parameters.Length > 1 && parameters[1] != 0 ? parameters[1] : 1f;
        var phase = time / period;
        var frame = Math.Min(count - 1, (int)(count * (phase - MathF.Floor(phase))));
        return _textures.GetRelative(name, Math.Max(frame, 0));
    }

    // Scroll 10029620: per component a speed, then per component a wrap (64); shift = speed·t mod wrap.
    private static Vector3 Scroll(int components, ReadOnlySpan<float> parameters, float time)
    {
        var count = CountUvw(components);
        var shift = Vector3.Zero;
        var index = 0;
        for (var axis = 0; axis < 3; axis++)
        {
            if ((components & (0x40 << axis)) == 0)
            {
                continue;
            }

            var speed = index < parameters.Length ? parameters[index] : 0f;
            var wrap = count + index < parameters.Length ? parameters[count + index] : 64f;
            var value = speed * time;
            value = wrap != 0 ? value - (wrap * MathF.Floor(value / wrap)) : value;
            shift = axis switch { 0 => shift with { X = value }, 1 => shift with { Y = value }, _ => shift with { Z = value } };
            index++;
        }

        return shift;
    }

    // Rotate 1002AC00: [0] turns per second, [1] phase in turns, [2..4] centre, [5..7] axis.
    private static Matrix Rotation(ReadOnlySpan<float> parameters, float time)
    {
        var turns = (P(parameters, 0, 1) * time) + P(parameters, 1, 0);
        var centre = new Vector3(P(parameters, 2, 0), P(parameters, 3, 0), P(parameters, 4, 0));
        var axis = new Vector3(P(parameters, 5, 0), P(parameters, 6, 0), P(parameters, 7, 1));
        axis = axis.LengthSquared() > 1e-10f ? Vector3.Normalize(axis) : Vector3.UnitZ;

        // The engine's matrix (1002B460) turns the other way than XNA's for the same angle.
        return Matrix.CreateTranslation(-centre) * Matrix.CreateFromAxisAngle(axis, -turns * MathHelper.TwoPi) * Matrix.CreateTranslation(centre);
    }

    private static float P(ReadOnlySpan<float> parameters, int i, float fallback) => i < parameters.Length ? parameters[i] : fallback;

    // Parameters of the u and v components in order; others (w) are skipped.
    private static Vector2 UvParameters(int components, ReadOnlySpan<float> parameters, float fallback)
    {
        var result = new Vector2(fallback);
        var index = 0;
        for (var axis = 0; axis < 3; axis++)
        {
            if ((components & (0x40 << axis)) == 0)
            {
                continue;
            }

            var value = index < parameters.Length ? parameters[index] : 0f;
            result = axis switch { 0 => result with { X = value }, 1 => result with { Y = value }, _ => result };
            index++;
        }

        return result;
    }

    private static int CountUvw(int components) =>
        ((components >> 6) & 1) + ((components >> 7) & 1) + ((components >> 8) & 1);

    // The operator's parameters, interpolated toward the next keyframe's, in the material's scratch.
    private Span<float> Parameters(LayerOperation operation, LayerOperation? next, float blend)
    {
        var count = operation.Parameters.Count;
        if (_parameters.Length < count)
        {
            _parameters = new float[count];
        }

        var values = _parameters.AsSpan(0, count);
        var lerp = next is not null && next.Parameters.Count == count;
        for (var i = 0; i < count; i++)
        {
            values[i] = lerp ? MathHelper.Lerp(operation.Parameters[i], next!.Parameters[i], blend) : operation.Parameters[i];
        }

        return values;
    }

    // When each keyframe of a sequence starts, and the end of the last one at [Count].
    private static float[] Starts(SurfaceSequence sequence)
    {
        var frames = sequence.KeyFrames;
        var starts = new float[frames.Count + 1];
        for (var i = 0; i < frames.Count; i++)
        {
            starts[i + 1] = starts[i] + Math.Max(frames[i].Duration, 0.0001f);
        }

        return starts;
    }

    // The keyframe at time t (10031360): frames follow each other by duration; with a repeat range
    // the part from frame a to frame b loops, otherwise the last frame holds. Returns the frame, the
    // one after it and how far the time is between them.
    private static (SurfaceKeyFrame Frame, SurfaceKeyFrame? Next, float Blend) FrameAt(SurfaceSequence sequence, float[] starts, float time)
    {
        var frames = sequence.KeyFrames;
        if (frames.Count == 1)
        {
            return (frames[0], null, 0);
        }

        var repeatStart = Math.Clamp(sequence.RepeatStart, 0, frames.Count - 1);
        var repeatEnd = Math.Clamp(sequence.RepeatEnd, 0, frames.Count - 1);
        if (repeatEnd > repeatStart && time > starts[repeatStart])
        {
            var loop = starts[repeatEnd] - starts[repeatStart];
            time = starts[repeatStart] + ((time - starts[repeatStart]) % loop);
        }
        else if (time >= starts[frames.Count - 1])
        {
            return (frames[^1], null, 0);
        }

        var index = 0;
        while (index + 1 < frames.Count && time >= starts[index + 1])
        {
            index++;
        }

        var next = index + 1 < frames.Count ? frames[index + 1] : null;
        return (frames[index], next, next is null ? 0 : (time - starts[index]) / (starts[index + 1] - starts[index]));
    }

    private static Vector4 Lerp(uint from, uint to, float blend)
    {
        static Vector4 Unpack(uint argb) =>
            new(((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f, (argb >> 24) / 255f);

        return Vector4.Lerp(Unpack(from), Unpack(to), blend);
    }
}
