using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>
/// The flags of a Particles system, its key FL (GameClasses.dll off_10200C58 and off_10200D10: a long
/// and a short name per bit; analysis/work/stage57/research-particles.md §1, §2.6).
/// </summary>
[Flags]
public enum ParticleFlags
{
    None = 0,

    /// <summary>fs: alpha by the emitter's speed at birth; a still history hides the system.</summary>
    FadeStill = 0x1,

    /// <summary>sd: the speed slows down by τ − τ^k/k.</summary>
    Slowdown = 0x2,

    /// <summary>nh: no history, the emitter's current matrix; set for good when the carrier keeps none.</summary>
    NoHistory = 0x4,

    /// <summary>qd: quads; set for good when a size is above 15.</summary>
    Quads = 0x8,

    /// <summary>pc: the shape's point gives the direction.</summary>
    PrimitiveCenter = 0x10,

    /// <summary>wr: the emitter's rotation is the world's.</summary>
    WorldRotation = 0x20,

    /// <summary>hf: only particles born while the history's flag was not 0.</summary>
    HistoryFlags = 0x40,

    /// <summary>sp: not read by the class.</summary>
    Spline = 0x80,

    /// <summary>al: stretched along the velocity.</summary>
    Align = 0x100,

    /// <summary>ct: runs by the clock, not by its carrier's time (GetParam(10)).</summary>
    ClientTime = 0x200,

    /// <summary>fe / erl: the time runs 0.025 s early.</summary>
    Early = 0x400,

    /// <summary>ihf: only particles born while the history's flag was 0.</summary>
    InverseHistoryFlags = 0x800,

    /// <summary>nl: no level of detail.</summary>
    NoLod = 0x1000,

    /// <summary>la: the acceleration in the emitter's axes.</summary>
    LocalAxes = 0x2000,

    /// <summary>sm: the motion stops after SMT.</summary>
    StopMotion = 0x4000,

    /// <summary>ncc: every vertex white and opaque.</summary>
    NoClampColors = 0x8000,

    /// <summary>sof: overflowing MP draws with surface 0.</summary>
    ShowOverflow = 0x10000,

    /// <summary>nccn: one colour noise for the four channels.</summary>
    NoChanneledColorNoise = 0x20000,

    /// <summary>ets: the size by the moment of birth within the effect's duration.</summary>
    EffectTimeSize = 0x40000,

    /// <summary>asq: al, a square when seen along the velocity.</summary>
    AlignSquare = 0x80000,

    /// <summary>ae: al, plus the emitter's speed from the history.</summary>
    AlignExtended = 0x100000,

    /// <summary>smo: the stop of sm by the smooth formula.</summary>
    SmoothStop = 0x200000,
}

/// <summary>The shapes particles are born in, the key DI (off_10200B5C); −1 for a name that is none of them.</summary>
public enum ParticleShape
{
    Unknown = -1,
    Point = 0,
    Cube = 1,
    Sphere = 2,
    Tube = 3,
    Cylinder = 4,
    Pyramid = 5,
    Tetraid = 6,
}

/// <summary>What the post-processing found among the keys (byte +481, 10115040).</summary>
[Flags]
public enum ParticleSetup : byte
{
    None = 0,

    /// <summary>SPA, SPB, OFA, OFB, DOFA or DOFB is not 0: a direction per particle.</summary>
    Directions = 0x1,

    /// <summary>OF or OFN is not 0.</summary>
    Offset = 0x2,

    /// <summary>VE or VEN is not 0.</summary>
    Speed = 0x4,

    /// <summary>AX or AXN is not 0.</summary>
    Acceleration = 0x8,

    /// <summary>DIS (times 10) is not (1, 1, 1) bit for bit — so also by default, when it is 0.</summary>
    ShapeScale = 0x10,

    /// <summary>LO is not 0.</summary>
    LocalOffset = 0x20,

    /// <summary>CON is not 0.</summary>
    ColorNoise = 0x40,
}

/// <summary>How a block of four values runs (101042C0): its mode bits.</summary>
[Flags]
public enum ParticleBlockMode
{
    /// <summary>All four 0: nothing (for AL: the system is not drawn).</summary>
    None = 1,

    /// <summary>All four the same.</summary>
    Constant = 2,

    /// <summary>v0 → v2 over the particle's life.</summary>
    Linear = 4,

    /// <summary>Between the lines v0 → v2 and v1 → v3 at a random point.</summary>
    Random = 8,

    /// <summary>Between the same lines by the smooth noise at the block's frequency.</summary>
    Noise = 16,
}

/// <summary>
/// A block of the class's seven floats (MV +300, RT +328, SZ +356, AL +384): v0…v3, the noise's
/// frequency (key ×0.1), a scale and the mode (101042C0).
/// </summary>
public record struct ParticleBlock
{
    public float V0;
    public float V1;
    public float V2;
    public float V3;
    public float Frequency;
    public float Scale;
    public ParticleBlockMode Mode;

    /// <summary>101042C0: the mode from the four values and the frequency.</summary>
    public void Classify()
    {
        if (V0 == V1 && V2 == V3)
        {
            Mode = V0 == V2 ? (V0 == 0 ? ParticleBlockMode.None : ParticleBlockMode.Constant) : ParticleBlockMode.Linear;
        }
        else
        {
            Mode = Frequency == 0 ? ParticleBlockMode.Random : ParticleBlockMode.Noise;
        }
    }

    /// <summary>The value of the lines v0 → v2 and v1 → v3 at <paramref name="t"/>, blended by <paramref name="weight"/> (10105D90, 100FA280, 1011E8C0).</summary>
    public readonly float At(float t, float weight)
    {
        var low = (float)(((double)V2 - V0) * t + V0);
        var span = (float)(((double)V3 - V1) * t + V1 - low);
        return (float)((double)span * weight + low);
    }
}

/// <summary>
/// The keys of a Particles system as the original keeps them (CXR_Model_Particles, GameClasses.dll):
/// the defaults (10115420), each key of the parameter string (slot 30, 10117CB0) and the values the
/// post-processing derives (10115040). Field comments give the original's offsets.
/// analysis/work/stage57/research-particles.md §1.
/// </summary>
public sealed class ParticleParameters
{
    // The flag names of FL, a name's position is its bit: both tables apply (sub_1000936A twice, OR).
    private static readonly ImmutableArray<string> LongFlagNames =
    [
        "fadestill", "slowdown", "nohistory", "quads", "primcenter", "worldrot", "hflags", "spline", "align", "ctime", "erl",
        "ihflags", "nolod", "localaxx", "stopmotion", "noclampcolors", "showoverflow", "nochanneledcolornoise", "ets", "asq", "ae", "smo",
    ];

    private static readonly ImmutableArray<string> ShortFlagNames =
    [
        "fs", "sd", "nh", "qd", "pc", "wr", "hf", "sp", "al", "ct", "fe", "ihf", "nl", "la", "sm", "ncc", "sof", "nccn", "ets", "asq", "ae", "smo",
    ];

    private static readonly ImmutableArray<string> ShapeNames = ["point", "cube", "sphere", "tube", "cylinder", "pyramid", "tetraid"];

    /// <summary>+104: the surface by name (SU before its first ' ' or '#'); DotParticle by default.</summary>
    public string Surface = "DotParticle";

    /// <summary>+108: the number after that separator, a draw priority offset of 0.01 each.</summary>
    public float SurfacePriority;

    /// <summary>
    /// The most births a system goes through in a frame and the most particles it draws, whatever its name
    /// asks for (docs/decisions.md, 67): the game's systems need 60 200 and 1500.
    /// </summary>
    public const int MostBirths = 65536;

    public const int MostParticles = 4096;

    /// <summary>+100 MP: the most particles a frame draws.</summary>
    public int MaxParticles = 500;

    /// <summary>+132 TS, +136 TO: the model's time is (time + TO)·TS.</summary>
    public float TimeScale = 1;

    public float TimeOffset;

    /// <summary>+140 DU, +144 DUN: a particle's life DU + (r − ½)·DUN.</summary>
    public float Duration = 3;

    public float DurationNoise;

    /// <summary>+148 OF, +152 OFN: a particle's offset along its direction.</summary>
    public float Offset;

    public float OffsetNoise;

    /// <summary>+156 VE, +160 VEN: its speed along its direction.</summary>
    public float Speed;

    public float SpeedNoise;

    /// <summary>+164 SMT and +168 its inverse: with sm the motion stops in SMT.</summary>
    public float StopTime;

    public float StopTimeInverse;

    /// <summary>+172 SD; +176 1/SD, +180 k = 1/SD + 1, +184 1/k: the slowdown of sd.</summary>
    public float Slowdown;

    public float SlowdownInverse;

    public float SlowdownPower;

    public float SlowdownPowerInverse;

    /// <summary>+188 LO: added to every particle's place.</summary>
    public Vector3 LocalOffset;

    /// <summary>+200 AX, +212 AXN: the acceleration AX + (r − ½)·AXN.</summary>
    public Vector3 Acceleration;

    public Vector3 AccelerationNoise;

    /// <summary>+224 SPA, +228 SPB, +232 OFA, +236 OFB, +240 DOFA, +244 DOFB: the cone of directions, in turns.</summary>
    public float SpreadA = 1;

    public float SpreadB = 1;

    public float OffsetA;

    public float OffsetB;

    public float DriftA;

    public float DriftB;

    /// <summary>+248 CO, +264 CON: the colour and its noise, RGBA 0…255.</summary>
    public Vector4 Color = new(255);

    public Vector4 ColorNoise;

    /// <summary>+280 FI, +284 1/FI: a particle fades in over FI; the system over 2·FI (+124, +128).</summary>
    public float FadeIn;

    public float FadeInInverse;

    public float SystemFadeIn;

    public float SystemFadeOut;

    /// <summary>+288 FS: the emitter's speed that makes an fs particle opaque.</summary>
    public float FadeStillSpeed = 1;

    /// <summary>+292 LS (1 by default), times 0.01 once parsed: the stretch of al particles along their velocity.</summary>
    public float Stretch = 1;

    /// <summary>+296 = 0.5 − 100·LS': how much of the emitter's speed ae adds.</summary>
    public float EmitterSpeedFactor = -0.5f;

    /// <summary>+300 MV: the offset by noise; its scale (+320) is 100, MV4 ×0.1 its frequency.</summary>
    public ParticleBlock Move = new() { Scale = 100, Mode = ParticleBlockMode.None };

    /// <summary>+328 RT: the rotation in radians.</summary>
    public ParticleBlock Rotation = new() { Mode = ParticleBlockMode.None };

    /// <summary>+356 SZ: the size.</summary>
    public ParticleBlock Size = new() { V0 = 10, V1 = 10, V2 = 10, V3 = 10, Mode = ParticleBlockMode.None };

    /// <summary>+384 AL: the alpha, v0 = v1 = AL0, v2 = v3 = AL1.</summary>
    public ParticleBlock Alpha = new() { V0 = 1, V1 = 1, Mode = ParticleBlockMode.None };

    /// <summary>+424 EP, +428 EPC: below 1, the share of particles the noise of the birth time lets through.</summary>
    public float EmitProbability = 1;

    public float EmitProbabilityFrequency = 1;

    /// <summary>+432 TC: seconds between births; +436 PP: particles per birth; +440 TCS: the jitter of a birth in TC.</summary>
    public float TimeCell = 0.01f;

    public int ParticlesPerCell = 1;

    public float TimeCellSpread = 1;

    /// <summary>+444 ES: births stop after ES seconds; 0 for never.</summary>
    public float EmitStop;

    /// <summary>+120 FL.</summary>
    public ParticleFlags Flags;

    /// <summary>+452 DI.</summary>
    public ParticleShape Shape;

    /// <summary>+456 DIS ×10: the shape's size.</summary>
    public Vector3 ShapeSize;

    /// <summary>+480 HO: the shape's surface only.</summary>
    public bool Hollow;

    /// <summary>+468 DR ×0.1: turns per second about Z, Y, X of the emitter.</summary>
    public Vector3 Rotate;

    /// <summary>+96: the scale of the random shift of the noise of SZ, RT and MV; no key sets it.</summary>
    public float NoiseShift = 100;

    /// <summary>+412: the average life DU + DUN/2.</summary>
    public float LifeAverage;

    /// <summary>+448: the history's step, LifeAverage · 0.06666667.</summary>
    public float HistoryStep;

    /// <summary>+481.</summary>
    public ParticleSetup Setup;

    /// <summary>Parses a parameter string: defaults, every key, then the post-processing.</summary>
    public static ParticleParameters Parse(string parameters)
    {
        var result = new ParticleParameters();
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            result.Evaluate(parameter);
        }

        result.Finish();
        return result;
    }

    /// <summary>The flags of an FL value (sub_1000936A with both tables).</summary>
    public static ParticleFlags ParseFlags(string value) =>
        (ParticleFlags)(KeyFlags.Parse(value, LongFlagNames) | KeyFlags.Parse(value, ShortFlagNames));

    /// <summary>
    /// The shape of a DI value (sub_100091DA): the first token, a number as it is, a name ignoring case;
    /// an unknown name is −1.
    /// </summary>
    public static ParticleShape ParseShape(string value)
    {
        var token = value.AsSpan().Trim();
        var end = token.IndexOfAny(" ,+");
        token = end < 0 ? token : token[..end];
        if (token.StartsWith("0x", StringComparison.Ordinal) || (!token.IsEmpty && char.IsAsciiDigit(token[0])))
        {
            return (ParticleShape)KeyFlags.Number(token.ToString());
        }

        for (var i = 0; i < ShapeNames.Length; i++)
        {
            if (token.Equals(ShapeNames[i], StringComparison.OrdinalIgnoreCase))
            {
                return (ParticleShape)i;
            }
        }

        return ParticleShape.Unknown;
    }

    /// <summary>
    /// A colour value (sub_1002F460 without normalising): with "0x" the integer ARGB as (R, G, B, A) in
    /// 0…255; otherwise up to four numbers — one is all four channels, three get alpha 255, two leave
    /// blue and alpha as they were, none of them is (0, 0, 0, 0).
    /// </summary>
    public static Vector4 ParseColor(string value, Vector4 previous)
    {
        if (value.Contains("0x", StringComparison.Ordinal))
        {
            var argb = (uint)KeyFlags.Number(value);
            return new Vector4((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
        }

        Span<float> channels = [previous.X, previous.Y, previous.Z, previous.W];
        var position = SkipToNumber(value, 0);
        var count = 0;
        for (; count < 4; count++)
        {
            channels[count] = ObjectPlacement.ParseFloat(value[position..]);
            position = SkipToNumber(value, SkipNumber(value, position));
            if (position == value.Length)
            {
                break;
            }
        }

        if (count == 0)
        {
            return new Vector4(channels[0]);
        }

        if (count == 2)
        {
            channels[3] = 255;
        }

        return new Vector4(channels[0], channels[1], channels[2], channels[3]);
    }

    /// <summary>Slot 30, 10117CB0: one key. Keys the class does not know are passed over.</summary>
    public void Evaluate(in ProceduralModelParameter parameter)
    {
        var value = parameter.Value;
        switch (parameter.Key)
        {
            case "SU":
                // sub_1000F13A with " #": split at the first ' ' or '#', so "name #3" gives priority 0
                // ("#3" is no number) and only "name#3" gives 3.
                var separator = value.AsSpan().IndexOfAny(' ', '#');
                Surface = separator < 0 ? value : value[..separator];
                SurfacePriority = separator < 0 ? 0 : ObjectPlacement.ParseFloat(value[(separator + 1)..]);
                break;
            case "MP": MaxParticles = Math.Min(KeyFlags.Number(value), MostParticles); break;
            case "TS": TimeScale = Float(value); break;
            case "TO": TimeOffset = Float(value); break;
            case "DU": Duration = Float(value); break;
            case "DUN": DurationNoise = Float(value); break;
            case "OF": Offset = Float(value); break;
            case "OFN": OffsetNoise = Float(value); break;
            case "VE": Speed = Float(value); break;
            case "VEN": SpeedNoise = Float(value); break;
            case "SD": Slowdown = Float(value); break;
            case "SMT": StopTime = Float(value); break;
            case "LO": LocalOffset = ObjectPlacement.ParseVector(value); break;
            case "AX": Acceleration = ObjectPlacement.ParseVector(value); break;
            case "AXN": AccelerationNoise = ObjectPlacement.ParseVector(value); break;
            case "SPA": SpreadA = Float(value); break;
            case "SPB": SpreadB = Float(value); break;
            case "OFA": OffsetA = Float(value); break;
            case "OFB": OffsetB = Float(value); break;
            case "DOFA": DriftA = Float(value); break;
            case "DOFB": DriftB = Float(value); break;
            case "MV0": Move.V0 = Float(value); break;
            case "MV1": Move.V1 = Float(value); break;
            case "MV2": Move.V2 = Float(value); break;
            case "MV3": Move.V3 = Float(value); break;
            case "MV4": Move.Frequency = Float(value); break;
            case "SZ0": Size.V0 = Float(value); break;
            case "SZ1": Size.V1 = Float(value); break;
            case "SZ2": Size.V2 = Float(value); break;
            case "SZ3": Size.V3 = Float(value); break;
            case "SZ4": Size.Frequency = Float(value); break;
            case "AL0": Alpha.V0 = Alpha.V1 = Float(value); break;
            case "AL1": Alpha.V2 = Alpha.V3 = Float(value); break;
            case "RT0": Rotation.V0 = Float(value); break;
            case "RT1": Rotation.V1 = Float(value); break;
            case "RT2": Rotation.V2 = Float(value); break;
            case "RT3": Rotation.V3 = Float(value); break;
            case "RT4": Rotation.Frequency = Float(value); break;
            case "FI": FadeIn = Float(value); break;
            case "FS": FadeStillSpeed = Float(value); break;
            case "LS": Stretch = Float(value); break;
            case "CO": Color = ParseColor(value, Color); break;
            case "CON": ColorNoise = ParseColor(value, ColorNoise); break;
            case "EP": EmitProbability = Float(value); break;
            case "EPC": EmitProbabilityFrequency = Float(value); break;
            case "TC": TimeCell = Float(value); break;
            case "PP": ParticlesPerCell = KeyFlags.Number(value); break;
            case "TCS": TimeCellSpread = Float(value); break;
            case "ES": EmitStop = Float(value); break;
            case "FL": Flags = ParseFlags(value); break;
            case "DI": Shape = ParseShape(value); break;
            case "DIS": ShapeSize = ObjectPlacement.ParseVector(value); break;
            case "HO": Hollow = KeyFlags.Number(value) != 0; break;
            case "DR": Rotate = ObjectPlacement.ParseVector(value); break;
        }
    }

    /// <summary>10115040: the scaled keys, the block modes, the derived values and the setup bits.</summary>
    public void Finish()
    {
        ShapeSize *= 10;
        Rotate *= 0.1f;
        Move.Frequency *= 0.1f;
        Size.Frequency *= 0.1f;
        Rotation.Frequency *= 0.1f;
        Move.Classify();
        Size.Classify();
        Rotation.Classify();
        Alpha.Classify();

        if (StopTime != 0)
        {
            StopTimeInverse = 1 / StopTime;
        }

        // 1/0 is infinite, as the original's x87 gives it; only sd reads these.
        SlowdownInverse = (float)(1.0 / Slowdown);
        SlowdownPower = (float)((double)SlowdownInverse + 1);
        SlowdownPowerInverse = (float)(1.0 / SlowdownPower);
        FadeInInverse = (float)(1.0 / FadeIn);
        SystemFadeIn = SystemFadeOut = (float)((double)FadeIn + FadeIn);
        LifeAverage = (float)((DurationNoise * 0.5) + Duration);
        HistoryStep = (float)(LifeAverage * (double)BitConverter.Int32BitsToSingle(0x3D888889));
        Stretch = (float)(Stretch * (double)BitConverter.Int32BitsToSingle(0x3C23D70A));
        var stretched = Stretch * -200.0;
        EmitterSpeedFactor = (float)(((1.0 - stretched) * 0.5) + stretched);

        Setup = ParticleSetup.None;
        if (SpreadA != 0 || OffsetA != 0 || DriftA != 0 || SpreadB != 0 || OffsetB != 0 || DriftB != 0)
        {
            Setup |= ParticleSetup.Directions;
        }

        if (Offset != 0 || OffsetNoise != 0)
        {
            Setup |= ParticleSetup.Offset;
        }

        if (Speed != 0 || SpeedNoise != 0)
        {
            Setup |= ParticleSetup.Speed;
        }

        if (Acceleration != Vector3.Zero || AccelerationNoise != Vector3.Zero)
        {
            Setup |= ParticleSetup.Acceleration;
        }

        // Compared as bits with 1.0f: −0 or a NaN counts as different too.
        var one = BitConverter.SingleToInt32Bits(1f);
        if (BitConverter.SingleToInt32Bits(ShapeSize.X) != one || BitConverter.SingleToInt32Bits(ShapeSize.Y) != one || BitConverter.SingleToInt32Bits(ShapeSize.Z) != one)
        {
            Setup |= ParticleSetup.ShapeScale;
        }

        if (LocalOffset != Vector3.Zero)
        {
            Setup |= ParticleSetup.LocalOffset;
        }

        if (ColorNoise != Vector4.Zero)
        {
            Setup |= ParticleSetup.ColorNoise;
        }

        if ((Flags & (ParticleFlags.AlignExtended | ParticleFlags.AlignSquare)) != 0)
        {
            Flags |= ParticleFlags.Align;
        }
    }

    // Val_fp64 stored as a float.
    private static float Float(string value) => ObjectPlacement.ParseFloat(value);

    // 1000344A: the next '-', '.' or digit at or after start.
    private static int SkipToNumber(string text, int start)
    {
        var i = start;
        while (i < text.Length && text[i] is not ('-' or '.' or (>= '0' and <= '9')))
        {
            i++;
        }

        return i;
    }

    // 1000340A: past the number at start — up to the first character after a digit that is neither
    // a digit nor '.'.
    private static int SkipNumber(string text, int start)
    {
        var digits = false;
        var i = start;
        for (; i < text.Length; i++)
        {
            if (text[i] is >= '0' and <= '9')
            {
                digits = true;
            }
            else if (text[i] != '.' && digits)
            {
                break;
            }
        }

        return i;
    }
}
