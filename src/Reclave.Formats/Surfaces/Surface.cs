using System.Numerics;

namespace Reclave.Formats.Surfaces;

/// <summary>Surface flags (CXW_Surface +8), named after the text keywords of MXR.dll 100341E0.</summary>
[Flags]
public enum SurfaceFlags : uint
{
    None = 0,
    Lighting = 0x1,
    Transparent = 0x2,
    Invisible = 0x4,
    Reflection = 0x8,
    Delete = 0x10,
    NeedDiffuse = 0x20,
    NeedSpecular = 0x40,
    NeedNormals = 0x80,
    NoCull = 0x100,
    Sky = 0x200,
    NoDynamicLight = 0x400,
    NoWallmark = 0x800,
    NoLightmap = 0x1000,

    /// <summary>Another version of the surface follows the record (<see cref="Surface.Next"/>).</summary>
    Chain = 0x2000,

    /// <summary>Editor keys follow the sequences (<see cref="Surface.Keys"/>).</summary>
    Keys = 0x4000,

    NeedReflectionMap = 0x10000,
    NeedRefractionMap = 0x20000,
    NoFog = 0x40000,
    Subdivision = 0x80000,
    NeedTangents = 0x100000,
    Generated = 0x400000,
    KeepAllVersions = 0x800000,
}

/// <summary>Layer flags (CXW_SurfaceLayer +24), named after the keywords of MXR.dll 10038040.</summary>
[Flags]
public enum LayerFlags : uint
{
    None = 0,
    MappingScale = 0x1,

    /// <summary>The layer is multiplied by the lightmap.</summary>
    Lighting = 0x2,

    Detail = 0x4,
    NoZWrite = 0x8,
    AlphaCompare = 0x10,
    Omni = 0x20,
    DirAlpha = 0x80,
    Specular = 0x100,
    Pow2 = 0x200,
    Pow4 = 0x400,
    Pow8 = 0x800,
    Pow16 = 0x1000,
    Transparent = 0x2000,
    Group = 0x4000,
    Invisible = 0x8000,
    NoFog = 0x10000,
    ForceFogBlack = 0x20000,
    ForceFogColor = 0x40000,
    ForceFogAlpha = 0x80000,
    Bump = 0x100000,
    MappingReference = 0x200000,
    NoColorWrite = 0x800000,
    NoAlphaWrite = 0x1000000,
}

/// <summary>How a layer is blended onto what is below it (CXW_SurfaceLayer +29).</summary>
public enum RasterMode : byte
{
    Replace,
    AlphaBlend,
    LightmapBlend,
    Mul,
    Add,
    AlphaAdd,
    AlphaMul,
    Mul2,
    MulAdd,
    OneAlpha,
    OneInvAlpha,
    DestAlphaBlend,
}

/// <summary>How the layer colour combines with its texture (CXW_SurfaceLayer +38).</summary>
public enum TextureEnvironment : byte
{
    Mul,
    Blend,
    Decal,
    Add,
    Sub,
}

/// <summary>Depth and alpha test functions (CXW_SurfaceLayer +39, +40).</summary>
public enum CompareFunction : byte
{
    None,
    Never,
    Less,
    Equal,
    LessEqual,
    Greater,
    NotEqual,
    GreaterEqual,
    Always,
}

/// <summary>Where the layer's texture coordinates come from (CXW_SurfaceLayer +28).</summary>
public enum LayerMapping : byte
{
    TexCoord = 0,
    Env = 2,
    Warp = 3,
    Env2 = 6,
    Projection = 7,
}

/// <summary>
/// A layer operation (CXW_LayerOperation, 20 bytes + parameters): <see cref="Name"/> such as
/// Scale, Offset, Wave, textureanim, genenv2; <see cref="Components"/> is a mask of x, y, z, nx,
/// ny, nz, u, v, w, b, g, r, a, attrib (bit 0 = x).
/// </summary>
public sealed record LayerOperation(byte Kind, byte Mode, int Components, string Name, IReadOnlyList<float> Parameters);

/// <summary>One texture layer of a keyframe (CXW_SurfaceLayer).</summary>
public sealed record SurfaceLayer(
    string Texture,
    LayerFlags Flags,
    LayerMapping Mapping,
    RasterMode RasterMode,
    uint Color,
    int TexCoordSet,
    int Unknown37,
    TextureEnvironment TextureEnvironment,
    CompareFunction DepthFunction,
    CompareFunction AlphaFunction,
    int AlphaReference,
    IReadOnlyList<LayerOperation> Operations);

/// <summary>
/// MEDIUM_FLAGS: what a volume is (Enclave.exe 41551A names them; analysis/exe.md §Среды BSP). The
/// physics solid mask of an object picks which of them stop it (default solid + physsolid + glass).
/// </summary>
[Flags]
public enum MediumFlags : uint
{
    None = 0,
    Solid = 1 << 0,
    PhysSolid = 1 << 1,
    PlayerSolid = 1 << 2,
    Glass = 1 << 3,
    CameraSolid = 1 << 4,
    Liquid = 1 << 5,
    Rain = 1 << 7,
    Air = 1 << 8,
    Visible = 1 << 9,
    DualSided = 1 << 10,
    Fog = 1 << 11,
    LitFog = 1 << 12,
    Invisible = 1 << 13,
    ClipFog = 1 << 14,
    Navigation = 1 << 15,
    AddFog = 1 << 16,
    FogNoTessellation = 1 << 17,
    Sky = 1 << 18,
    NavGridFlags = 1 << 19,
    NoMerge = 1 << 20,
    NoStructureMerge = 1 << 21,
    DepthFog = 1 << 22,
}

/// <summary>What a keyframe says about the volume behind the surface (CXR_MediumDesc, 100 bytes in memory).</summary>
public readonly record struct MediumDescription(
    uint Flags,
    float CsgPriority,
    float Density,
    float Thickness,
    uint Color,
    Vector3 Velocity,
    Vector3 RotationPivot,
    Vector3 RotationAxis,
    float Rotation,
    Vector4 FogPlane,
    float FogDensity,
    float FogAttenuation,
    uint FogColor,
    uint FogResolution,
    uint User1,
    uint User2)
{
    /// <summary>
    /// The medium the engine answers with inside solid space, BSP node 0 (MXR.dll 100E5260): solid,
    /// density and thickness 1, white.
    /// </summary>
    public static MediumDescription SolidSpace { get; } =
        new((uint)MediumFlags.Solid, 0, 1, 1, 0xFFFFFFFF, default, default, default, 0, default, 0, 0, 0, 0, 0, 0);

    /// <summary>
    /// The medium the world starts every query with (GameWorld.dll 10110430, then 101107C0): air,
    /// visible, navigable, density 0.001, thickness 0.02, fog plane (1, 0, 0, 0), fog density 1, fog
    /// resolution 128. A level's own air has the same flags and never replaces it.
    /// </summary>
    public static MediumDescription DefaultAir { get; } =
        new((uint)(MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation), 0, 0.001f, 0.02f, 0xFFFFFFFF, default, default, default, 0, new Vector4(1, 0, 0, 0), 1, 0, 0xFFFFFFFF, 128, 0, 0);

    public MediumFlags MediumFlags => (MediumFlags)Flags;
}

/// <summary>One keyframe (CXW_SurfaceKeyFrame): the layers drawn during <see cref="Duration"/> seconds.</summary>
public sealed record SurfaceKeyFrame(
    float Duration,
    Vector2 PolygonOffset,
    string FogMask,
    float Friction,
    float Elasticity,
    uint MaterialType,
    IReadOnlyList<uint> User,
    IReadOnlyList<float> UserFloats,
    MediumDescription Medium,
    IReadOnlyList<SurfaceLayer> Layers);

/// <summary>A keyframe sequence (CXW_SurfaceSequence); frames from RepeatStart to RepeatEnd loop.</summary>
public sealed record SurfaceSequence(int RepeatStart, int RepeatEnd, float TimeStart, float TimeEnd, IReadOnlyList<SurfaceKeyFrame> KeyFrames);

/// <summary>
/// A surface (material), CXW_Surface: flags, sequences of keyframes of layers, editor keys, and
/// possibly further versions of itself for other hardware (<see cref="Next"/>). Binary form:
/// <see cref="SurfaceBinary"/>; text form: the .xtx files (SurfaceText). Layout:
/// analysis/formats/surfaces.md.
/// </summary>
public sealed class Surface
{
    public Surface(
        string name,
        SurfaceFlags flags,
        string nodeName,
        uint controller,
        uint occlusionMask,
        float drawOrder,
        int options,
        int requirements,
        uint smoothGroup,
        float smoothAngle,
        IReadOnlyList<SurfaceSequence> sequences,
        IReadOnlyDictionary<string, string> keys,
        Surface? next)
    {
        Name = name;
        Flags = flags;
        NodeName = nodeName;
        Controller = controller;
        OcclusionMask = occlusionMask;
        DrawOrder = drawOrder;
        Options = options;
        Requirements = requirements;
        SmoothGroup = smoothGroup;
        SmoothAngle = smoothAngle;
        Sequences = sequences;
        Keys = keys;
        Next = next;
    }

    public string Name { get; }

    public SurfaceFlags Flags { get; }

    public string NodeName { get; }

    public uint Controller { get; }

    public uint OcclusionMask { get; }

    public float DrawOrder { get; }

    /// <summary>Bits: simple0..3, hq0..3.</summary>
    public int Options { get; }

    /// <summary>Биты: dualtex=1, trippletex=2, quadtex=4, GenReflection=16, NV20=32.</summary>
    public int Requirements { get; }

    public uint SmoothGroup { get; }

    public float SmoothAngle { get; }

    public IReadOnlyList<SurfaceSequence> Sequences { get; }

    /// <summary>Editor keys (XR_PARSE, OGR_NAME, ...).</summary>
    public IReadOnlyDictionary<string, string> Keys { get; }

    /// <summary>The next version of this surface in the chain, or null.</summary>
    public Surface? Next { get; }

    /// <summary>This surface and the versions chained after it.</summary>
    public IEnumerable<Surface> Versions()
    {
        for (var surface = this; surface is not null; surface = surface.Next)
        {
            yield return surface;
        }
    }

    /// <summary>MXR100317D0: точное совпадение, иначе минимум различий восьми битов; при отсутствии подходящих — исходная версия.</summary>
    public Surface SelectVersion(int options, int capabilities, Func<Surface, bool>? available = null)
    {
        var best = this;
        var distance = 32;
        foreach (var version in Versions())
        {
            if ((version.Requirements & capabilities) != version.Requirements) { continue; }
            if (available is not null && !available(version)) { continue; }
            if (version.Options == options) { return version; }
            var score = System.Numerics.BitOperations.PopCount((uint)(version.Options ^ options) & 255);
            if (score < distance) { best = version; distance = score; }
        }
        return best;
    }

    /// <summary>Tool surfaces (*NODRAW, *AIR, *PHYSICAL, ...) are never drawn.</summary>
    public bool IsTool => Name.StartsWith('*');

    /// <summary>
    /// The first keyframe of the first sequence (CXW_Surface slot 9, GetBaseFrame, MXR.dll 10032AD0):
    /// physics reads its medium and USER0 (1 marks a ladder); null for a surface without frames.
    /// </summary>
    public SurfaceKeyFrame? BaseFrame => Sequences.Count > 0 && Sequences[0].KeyFrames.Count > 0 ? Sequences[0].KeyFrames[0] : null;

    public override string ToString() => Name;
}
