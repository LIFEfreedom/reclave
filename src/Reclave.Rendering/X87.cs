namespace Reclave.Rendering;

/// <summary>
/// The integer conversions the original's models make on the x87 under the game's control word
/// (53-bit precision, round to nearest): fistp and the "floor" its code builds from it.
/// </summary>
internal static class X87
{
    /// <summary>fistp: to the nearest integer, ties to even; out of range the integer indefinite 0x80000000.</summary>
    public static int Fistp(double value)
    {
        var rounded = Math.Round(value, MidpointRounding.ToEven);
        return rounded is >= int.MinValue and <= int.MaxValue ? (int)rounded : int.MinValue;
    }

    /// <summary>
    /// The cell of a float as the models take it: fistp of x − 0.5 (x + 0.5 when its sign bit is set),
    /// so on an exact odd integer one less than the integer.
    /// </summary>
    public static int Cell(float x) => Fistp(BitConverter.SingleToInt32Bits(x) < 0 ? x + 0.5 : x - 0.5);

    /// <summary>__ftol2: truncation toward zero to 64 bits, of which the caller keeps the low 32.</summary>
    public static int Truncate(double value) => double.IsFinite(value) && Math.Abs(value) < 9.2e18 ? unchecked((int)(long)value) : 0;
}
