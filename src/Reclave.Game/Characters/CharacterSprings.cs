using System.Numerics;

namespace Reclave.Game.Characters;

/// <summary>
/// The critically damped springs of a character, in fixed point as the game keeps them: the rate
/// changes by −(k·v + k²/4·(x − target))/256 a tick and the place by the new rate/256; every cast
/// truncates.
/// </summary>
public static class CharacterSprings
{
    /// <summary>
    /// One tick of the spring of 101521D0 (places and rates in 1/512): the NPC's velocity for its
    /// animation (k = 200), the camera's eye (320) and offset (160).
    /// </summary>
    public static void Step(ref float place, ref float rate, float target, int k)
    {
        var x = (long)(place * 512.0);
        var v = (long)(rate * 512.0);
        var change = (long)((-((double)v * k) - ((double)(int)(x - (long)(target * 512.0)) * k * k * 0.25)) * 0.00390625);
        var next = (int)change + v;
        place = (float)((x + ((int)next >> 8)) * 0.001953125);
        rate = (float)(next * 0.001953125);
    }

    /// <summary>The spring of 101521D0 on each axis of a vector.</summary>
    public static void Step(ref Vector3 place, ref Vector3 rate, Vector3 target, int k)
    {
        Step(ref place.X, ref rate.X, target.X, k);
        Step(ref place.Y, ref rate.Y, target.Y, k);
        Step(ref place.Z, ref rate.Z, target.Z, k);
    }

    /// <summary>
    /// One tick of the spring the camera writes inline (1013D720, 1013BF40, 10133810): the values
    /// in hundredths, then in 1/256.
    /// </summary>
    public static void StepHundredths(ref float place, ref float rate, float target, int k)
    {
        var v = (int)(rate * 100 * 256);
        var x = (int)(place * 100 * 256);
        var t = (int)((float)(target * 100.0) * 256);
        var change = (long)((((double)v * -k) - ((double)(x - t) * k * k * 0.25)) * 0.00390625);
        var next = v + (int)change;
        rate = (float)(next * 0.00390625) * 0.0099999998f;
        place = (float)((x + (next >> 8)) * 0.00390625) * 0.0099999998f;
    }

    /// <summary>The same spring on plain values in 1/256 (the landing dip, 1013BF40).</summary>
    public static void StepFixed(ref float place, ref float rate, float target, int k)
    {
        var v = (int)(rate * 256);
        var x = (int)(place * 256);
        var t = (int)(target * 256);
        var change = (long)((((double)v * -k) - ((double)(x - t) * k * k * 0.25)) * 0.00390625);
        var next = v + (int)change;
        rate = (float)(next * 0.00390625);
        place = (float)((x + (next >> 8)) * 0.00390625);
    }
}
