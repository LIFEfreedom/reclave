namespace Reclave.Formats;

/// <summary>Guards array allocations against counts that outrun the data.</summary>
internal static class Counts
{
    /// <exception cref="InvalidDataException">
    /// <paramref name="count"/> is negative or needs more than <paramref name="dataLength"/> bytes.
    /// </exception>
    public static void CheckCount(int count, int elementSize, int dataLength, string what)
    {
        if (count < 0 || (long)count * elementSize > dataLength)
        {
            throw new InvalidDataException($"{what}: {dataLength} bytes do not hold {count} elements of at least {elementSize}.");
        }
    }
}
