using System.Security.Cryptography;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The shared deterministic tables of stage 5.7, step 3: MCCDyn's MFloat_GetRand table and its sine
/// table, both against the hashes of the emulator's dump (analysis/work/stage57/mfloat-*.txt), and
/// GameClasses' two noise tables with their samplers (100EB0B0/100EB200, 1005F210/1005F370).
/// </summary>
public sealed class RandomTableTests
{
    [Fact]
    public void TheRandomTableIsRandFromSeedOneTimesTheFactorAsTheEmulatorDumpedIt()
    {
        Assert.Equal(516, MFloatRandom.Table.Length);
        Assert.Equal("8c518c9f19ad310e857801cd2566e510dd8eb9d82d3d871055af5c22bccc664d", Hash(MFloatRandom.Table.AsSpan(0, 512)));
        Assert.Equal("2b79f8623179f5766c87c9c534d1fcf7dac95be455f12cf83794e4656185f586", Hash(MFloatRandom.Table.AsSpan()));
        Assert.Equal([41, 18467, 6334, 26500], MFloatRandom.Words.Take(4).Select(word => (int)word));

        // Spot values of the dump: bits of [0], [1], [511].
        Assert.Equal(0x3AA40148, BitConverter.SingleToInt32Bits(MFloatRandom.Table[0]));
        Assert.Equal(0x3F104721, BitConverter.SingleToInt32Bits(MFloatRandom.Table[1]));
        Assert.Equal(0x3F282150, BitConverter.SingleToInt32Bits(MFloatRandom.Table[511]));

        // GetRand wraps every 512; the copies repeat the first four.
        Assert.Equal(MFloatRandom.Table[3], MFloatRandom.Table[515]);
        Assert.Equal(MFloatRandom.Table[5], MFloatRandom.GetRand(512 + 5));
        Assert.Equal(MFloatRandom.Table[511], MFloatRandom.GetRand(-1));
        Assert.All(MFloatRandom.Table, value => Assert.InRange(value, 0f, 1f));
    }

    [Fact]
    public void TheSineTableIsATurnInTwoHundredFiftySixStepsAsTheEmulatorDumpedIt()
    {
        Assert.Equal(260, MFloatRandom.Sine.Length);
        Assert.Equal("f4d17a68b17af84439f6bc8f57ffd86733ae655e486124822afca0c9fc550db4", Hash(MFloatRandom.Sine.AsSpan(0, 256)));
        Assert.Equal(0x3CC90AB0, BitConverter.SingleToInt32Bits(MFloatRandom.Sine[1]));
        Assert.Equal(1f, MFloatRandom.Sine[64]);
        Assert.Equal(MFloatRandom.Sine[2], MFloatRandom.Sine[258]);
    }

    [Fact]
    public void TheEffectsNoiseIsThreeClampedSinesOverATurn()
    {
        Assert.Equal(1024, NoiseTables.Effects.Length);
        Assert.All(NoiseTables.Effects, value => Assert.InRange(value, 0f, 1f));

        // The formula of 100EB0B0 in doubles from the DLL's float constants, entry by entry.
        for (var i = 0; i < 1024; i += 37)
        {
            var x = i / 1024.0;
            var sum = (C(Math.Sin(x * 18.849556f)) * 0.5) + (C(Math.Sin((x + 0.3f) * 43.9823f)) * 0.25) + (C(Math.Sin((x + 0.7f) * 81.681412f)) * 0.125);
            Assert.Equal((float)(((sum * 1.1428572f) + 1) * 0.5), NoiseTables.Effects[i]);
        }

        // The table as this build computes it, pinned: a change of the formula or its precision shows.
        Assert.Equal(EffectsHash, Hash(NoiseTables.Effects.AsSpan()));
    }

    [Fact]
    public void TheEffectsNoiseRoundsItsStepToTheNearestAndInterpolatesInAStep()
    {
        var table = NoiseTables.Effects;

        // x · 260 865 = 256 · k is entry k; 1019 steps make a period of ≈ 1.0045.
        Assert.Equal(table[0], NoiseTables.Effect(0));
        Assert.Equal(table[1], NoiseTables.Effect(256 / 260865f));
        Assert.Equal(table[0], NoiseTables.Effect(1024 * 256 / 260865f));

        // fistp, not a truncation: 255.7 is step 256 — entry 1 itself.
        Assert.Equal(table[1], NoiseTables.Effect(255.7f / 260865f));

        // Half way between two entries by (v & 255)/255.
        var v = (int)Math.Round((float)(128 / 260865f * 260865.0));
        Assert.Equal(128, v);
        Assert.Equal((float)(table[0] + (128 * (double)(1 / 255f) * (table[1] - (double)table[0]))), NoiseTables.Effect(128 / 260865f));
    }

    [Fact]
    public void TheButterflyNoiseHasAFourthOctaveAndItsOwnStep()
    {
        Assert.Equal(2048, NoiseTables.Butterfly.Length);
        Assert.All(NoiseTables.Butterfly, value => Assert.InRange(value, 0f, 1f));
        var first = (C(Math.Sin((double)0.3f * 43.9823f)) * 0.25) + (C(Math.Sin((double)0.7f * 81.681412f)) * 0.125) + (C(Math.Sin((double)0.13f * 157.07964f)) * 0.0625);
        Assert.Equal((float)(((first * 1.0666667f) + 1) * 0.5), NoiseTables.Butterfly[0]);
        Assert.Equal(ButterflyHash, Hash(NoiseTables.Butterfly.AsSpan()));

        // 1005F370: x · f · 521 985, the step of 256 an entry, wrapping at 2048.
        Assert.Equal(NoiseTables.Butterfly[0], NoiseTables.ButterflyNoise(0, 3));
        Assert.Equal(NoiseTables.Butterfly[3], NoiseTables.ButterflyNoise(768 / 521985f, 1));
        Assert.Equal(NoiseTables.Butterfly[2047], NoiseTables.ButterflyNoise(-256 / 521985f, 1));
    }

    // The tables as built here, in double precision (53-bit x87 control); a Python model of the same
    // arithmetic gives the same hashes. Under 24-bit precision 932 of the 1 024 entries would differ
    // by an ulp or so: which precision the DLL's initializers ran under is not known.
    private const string EffectsHash = "dddd18e42165e822e2ab468d67f486130fce70bb32c2f0f70fd5b8f6047702b1";

    private const string ButterflyHash = "42a66d7f6047d0255145daff41890451b323f6ca4b6df68074fbb39c89828318";

    private static double C(double value) => Math.Clamp(value, -1, 1);

    private static string Hash(ReadOnlySpan<float> values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), values[i]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}
