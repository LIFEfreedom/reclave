using System.Collections.Immutable;

namespace Reclave.Engine;

/// <summary>
/// The engine's table of random numbers (MCCDyn.dll MFloat_Init 1005A3D0, MFloat_GetRand 1005A3B0):
/// the first 512 numbers of MSVC rand() from its initial seed 1 — MFloat_Init is the module's only
/// caller of rand and nothing seeds it — times the float 0x38000100 (≈ 1/32 767), each stored as a
/// float, then four copies of the first ones, so a reader of four in a row never wraps. Effects take
/// their "random" numbers from here by an index: the same seed gives the same picture on every
/// client. SHA-256 of the 512 floats, little-endian, as the emulator dumped them
/// (analysis/work/stage57/mfloat-table.txt): 8c518c9f19ad310e857801cd2566e510dd8eb9d82d3d871055af5c22bccc664d.
/// The sine table MFloat_Init builds beside it is <see cref="Sine"/>.
/// </summary>
public static class MFloatRandom
{
    /// <summary>The numbers of the table, without the copies.</summary>
    public const int Count = 512;

    /// <summary>The steps of <see cref="Sine"/> over a turn, without the copies.</summary>
    public const int SineCount = 256;

    // 3.0518509e-5, the factor MFloat_Init multiplies with (flt_100653A8).
    private const int FactorBits = 0x38000100;

    /// <summary>The 512 rand() numbers (0 … 32 767) the table is made of, in their order.</summary>
    public static readonly ImmutableArray<ushort> Words = MakeWords();

    /// <summary>The table: 512 numbers in [0, 1] and four copies of the first ones (516 floats).</summary>
    public static readonly ImmutableArray<float> Table = MakeTable(Words);

    /// <summary>
    /// The sine of a turn in 256 steps, sin(i · 0.0078125 · π) stored as floats, and four copies of the
    /// first ones (MFloat_GetSineTable); SHA-256 of the 256 floats f4d17a68b17af84439f6bc8f57ffd86733ae655e486124822afca0c9fc550db4.
    /// </summary>
    public static readonly ImmutableArray<float> Sine = MakeSine();

    /// <summary>MFloat_GetRand: the number at <paramref name="index"/>, wrapping every 512.</summary>
    public static float GetRand(int index) => Table[index & (Count - 1)];

    // x = x · 214 013 + 2 531 011, the result bits 16…30 of x (MSVC's rand, seed 1).
    private static ImmutableArray<ushort> MakeWords()
    {
        var words = ImmutableArray.CreateBuilder<ushort>(Count);
        var x = 1u;
        for (var i = 0; i < Count; i++)
        {
            x = unchecked((x * 214013) + 2531011);
            words.Add((ushort)((x >> 16) & 0x7FFF));
        }

        return words.MoveToImmutable();
    }

    // fild rand; fmul float; fstp float: the product is exact in a double (15 × 24 bits) and is
    // rounded once to a float, as the x87 store does.
    private static ImmutableArray<float> MakeTable(ImmutableArray<ushort> words)
    {
        var factor = (double)BitConverter.Int32BitsToSingle(FactorBits);
        var table = ImmutableArray.CreateBuilder<float>(Count + 4);
        foreach (var word in words)
        {
            table.Add((float)(word * factor));
        }

        for (var i = 0; i < 4; i++)
        {
            table.Add(table[i]);
        }

        return table.MoveToImmutable();
    }

    // fild i; fmul 0.0078125f; fmul π (a double); fsin; fstp float — the products are exact or
    // rounded to a double as the 53-bit x87 precision of the process does.
    private static ImmutableArray<float> MakeSine()
    {
        var sine = ImmutableArray.CreateBuilder<float>(SineCount + 4);
        for (var i = 0; i < SineCount; i++)
        {
            sine.Add((float)Math.Sin(i * 0.0078125 * Math.PI));
        }

        for (var i = 0; i < 4; i++)
        {
            sine.Add(sine[i]);
        }

        return sine.MoveToImmutable();
    }
}

/// <summary>
/// The smooth noise tables of GameClasses.dll: a sum of clamped sines over one period, sampled with
/// linear steps between the entries. <see cref="Effects"/> is the table of the particles, the
/// spheres, the camera's shake and the other models (the class built by 100EB0B0, sampled by
/// 100EB200; the DLL's static initializers build one at 1021CE30 for the particles and one at
/// 1021F498 for the shake, the models keep their own copies — all of the same numbers);
/// <see cref="Butterfly"/> is the butterflies' (1005F210, sampled by 1005F370). The tables are built
/// as the original's x87 code builds them, in double precision from the DLL's float constants
/// (their bits below), each entry stored as a float; fsin and the CRT's sin agree here to well below
/// a float's step.
/// </summary>
public static class NoiseTables
{
    /// <summary>The entries of <see cref="Effects"/>.</summary>
    public const int EffectsCount = 1024;

    /// <summary>The entries of <see cref="Butterfly"/>.</summary>
    public const int ButterflyCount = 2048;

    // 100EB0B0 and 1005F210: 18.849556 (6π), 43.9823 (14π), 81.681412 (26π), 157.07964 (50π), the
    // phases 0.3, 0.7 and 0.13, and the scales 1.1428572 (8/7) and 1.0666667 (16/15).
    private const int SixPi = 0x4196CBE4;
    private const int FourteenPi = 0x422FEDE0;
    private const int TwentySixPi = 0x42A35CE2;
    private const int FiftyPi = 0x431D1463;
    private const int PhaseA = 0x3E99999A;
    private const int PhaseB = 0x3F333333;
    private const int PhaseC = 0x3E051EB8;
    private const int EffectsScale = 0x3F924925;
    private const int ButterflyScale = 0x3F888889;

    // 1005F210's step of x, 0.00048851978 (≈ 1/2047, not 1/2048).
    private const int ButterflyStep = 0x3A001002;

    // The samplers: 1/255 (both), 260 865 = 1019 · 256 (100EB200), 521 985 = 2039 · 256 + 1 (1005F370).
    private const int OneOver255 = 0x3B808081;

    /// <summary>
    /// 100EB0B0: T[i] = ((c(sin 6πx)·0.5 + c(sin 14π(x + 0.3))·0.25 + c(sin 26π(x + 0.7))·0.125)·8/7 + 1)·0.5,
    /// x = i/1024, c clamping to [−1, 1]; values in [0, 1].
    /// </summary>
    public static readonly ImmutableArray<float> Effects = MakeEffects();

    /// <summary>
    /// 1005F210: the same three sines and a fourth, c(sin 50π(x + 0.13))·0.0625, scaled by 16/15;
    /// x = i · 0.00048851978 (float), i = 0 … 2047.
    /// </summary>
    public static readonly ImmutableArray<float> Butterfly = MakeButterfly();

    /// <summary>
    /// 100EB200: the noise of <see cref="Effects"/> at <paramref name="x"/>, period ≈ 1.0045:
    /// v = (float)(x · 260 865) rounded to the nearest integer (fistp), i = (v ≫ 8) &amp; 1023,
    /// T[i] + (v &amp; 255)·(1/255)·(T[i + 1] − T[i]). The original returns the x87 value, which its
    /// callers store as a float.
    /// </summary>
    public static float Effect(float x)
    {
        var v = Round((float)(x * 260865.0));
        var i = (v >> 8) & (EffectsCount - 1);
        var a = (double)Effects[i];
        var fraction = (v & 255) * (double)Single(OneOver255);
        return (float)(a + (fraction * (Effects[(i + 1) & (EffectsCount - 1)] - a)));
    }

    /// <summary>
    /// 1005F370: the butterflies' noise of <paramref name="x"/> at <paramref name="frequency"/>:
    /// v = (float)(x · f · 521 985) rounded to the nearest integer, i = (v ≫ 8) &amp; 2047,
    /// T[i] + (T[i + 1] − T[i])·(v &amp; 255)·(1/255).
    /// </summary>
    public static float ButterflyNoise(float x, float frequency)
    {
        var v = Round((float)((double)x * frequency * 521985.0));
        var i = (v >> 8) & (ButterflyCount - 1);
        var a = (double)Butterfly[i];
        var step = (Butterfly[(i + 1) & (ButterflyCount - 1)] - a) * (v & 255);
        return (float)(a + (step * Single(OneOver255)));
    }

    // fistp under the default control word: to the nearest, ties to even; out of range the integer
    // indefinite.
    private static int Round(float value)
    {
        var rounded = Math.Round((double)value, MidpointRounding.ToEven);
        return rounded is >= int.MinValue and <= int.MaxValue ? (int)rounded : int.MinValue;
    }

    private static double Single(int bits) => BitConverter.Int32BitsToSingle(bits);

    private static double Clamped(double value) => Math.Clamp(value, -1, 1);

    private static ImmutableArray<float> MakeEffects()
    {
        var table = ImmutableArray.CreateBuilder<float>(EffectsCount);
        for (var i = 0; i < EffectsCount; i++)
        {
            // fild i; fmul 0.0009765625f; fst x (exact as a float).
            var x = (double)(float)(i * 0.0009765625);
            var sum = (Clamped(Math.Sin(x * Single(SixPi))) * 0.5) + (Clamped(Math.Sin((x + Single(PhaseA)) * Single(FourteenPi))) * 0.25);
            sum = (Clamped(Math.Sin((x + Single(PhaseB)) * Single(TwentySixPi))) * 0.125) + sum;
            table.Add((float)(((sum * Single(EffectsScale)) + 1) * 0.5));
        }

        return table.MoveToImmutable();
    }

    private static ImmutableArray<float> MakeButterfly()
    {
        var table = ImmutableArray.CreateBuilder<float>(ButterflyCount);
        for (var i = 0; i < ButterflyCount; i++)
        {
            // fild i; fmul step; fst x: x is the product stored as a float, its first use the double.
            var product = i * Single(ButterflyStep);
            var x = (double)(float)product;
            var sum = (Clamped(Math.Sin(product * Single(SixPi))) * 0.5) + (Clamped(Math.Sin((x + Single(PhaseA)) * Single(FourteenPi))) * 0.25);
            sum += Clamped(Math.Sin((x + Single(PhaseB)) * Single(TwentySixPi))) * 0.125;
            sum = (Clamped(Math.Sin((x + Single(PhaseC)) * Single(FiftyPi))) * 0.0625) + sum;
            table.Add((float)(((sum * Single(ButterflyScale)) + 1) * 0.5));
        }

        return table.MoveToImmutable();
    }
}
