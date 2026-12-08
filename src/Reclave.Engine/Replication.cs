using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Protocol;

namespace Reclave.Engine;

/// <summary>
/// Marks a state struct that goes to clients (docs/architecture.md, Р8): the Generators project
/// gives it an <see cref="IReplicated{TSelf}"/> delta codec over its fields.
/// </summary>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class ReplicatedAttribute : Attribute
{
}

/// <summary>
/// A state that goes to clients as the difference with what the client already has: the server
/// keeps a mirror of each client's copy and writes <see cref="WriteDelta"/> against it (Р7).
/// </summary>
public interface IReplicated<TSelf>
    where TSelf : unmanaged, IReplicated<TSelf>
{
    /// <summary>Writes what differs from <paramref name="baseline"/>; false and nothing written when nothing does.</summary>
    static abstract bool WriteDelta(ref NetWriter writer, in TSelf current, in TSelf baseline);

    /// <summary>Applies a delta that <see cref="WriteDelta"/> wrote.</summary>
    static abstract void ReadDelta(ref NetReader reader, ref TSelf target);
}

/// <summary>
/// A sound started during a tick (Sound_At): clients hear it with the tick's update.
/// <paramref name="Sound"/> is a world resource number; <paramref name="Mode"/> 0 plays it at the
/// position, 1 everywhere, 2 along the segment from the position by <paramref name="Direction"/>.
/// </summary>
[WireFormat]
public readonly record struct SoundEvent(Vector3 Position, int Sound, int Mode, float Volume, Vector3 Direction = default)
{
    /// <summary>
    /// As the wire carries it (GW:100AF4E0, 100D52C0): the volume clamped to [0, 1] as a byte,
    /// position and direction as whole units, the fraction dropped.
    /// </summary>
    public Protocol.SoundRecord ToRecord() => new(
        (ushort)Sound,
        (byte)(Math.Clamp(Volume, 0, 1) * 255),
        (sbyte)Mode,
        Whole(Position.X),
        Whole(Position.Y),
        Whole(Position.Z),
        Whole(Direction.X),
        Whole(Direction.Y),
        Whole(Direction.Z));

    public static SoundEvent FromRecord(in Protocol.SoundRecord record) => new(
        new Vector3(record.X, record.Y, record.Z),
        record.Sound,
        record.Mode,
        record.Volume / 255f,
        new Vector3(record.DirectionX, record.DirectionY, record.DirectionZ));

    private static short Whole(float value) => (short)Math.Clamp((int)value, short.MinValue, short.MaxValue);
}

/// <summary>Comparisons the generated codecs use: floating point by bits, so -0 and NaN changes are not lost.</summary>
public static class Replication
{
    public static bool Same(float a, float b) => BitConverter.SingleToUInt32Bits(a) == BitConverter.SingleToUInt32Bits(b);

    public static bool Same(double a, double b) => BitConverter.DoubleToUInt64Bits(a) == BitConverter.DoubleToUInt64Bits(b);

    public static bool Same(Vector2 a, Vector2 b) => Same(a.X, b.X) && Same(a.Y, b.Y);

    public static bool Same(Vector3 a, Vector3 b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Z, b.Z);

    public static bool Same(Vector4 a, Vector4 b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Z, b.Z) && Same(a.W, b.W);

    public static bool Same(Quaternion a, Quaternion b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Z, b.Z) && Same(a.W, b.W);
}

/// <summary>
/// A digest of what a client holds after an update (xdfdump net-check, docs/plans/stage-4-network.md
/// step 9): FNV-1a 64 over every copy in index order — index, generation, class number, the core's
/// and the class state's bytes — and over the update's sounds, net messages and messages to client
/// classes as the wire carries them. The server computes the same over its mirror of the client: equal digests mean the client
/// holds exactly what the server sent it, whatever carried it.
/// </summary>
public ref struct UpdateDigest()
{
    private ulong _hash = 0xCBF29CE484222325UL;

    public readonly ulong Value => _hash;

    public void Add(scoped ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            _hash = (_hash ^ b) * 0x100000001B3UL;
        }
    }

    public void Add(int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        Add(bytes);
    }

    public void AddObject(int index, ushort generation, int classNumber, scoped in ObjectCore core, scoped ReadOnlySpan<byte> state)
    {
        Add(index);
        Add(generation);
        Add(classNumber);
        Add(MemoryMarshal.AsBytes(new ReadOnlySpan<ObjectCore>(in core)));
        Add(state.Length);
        Add(state);
    }

    public void AddSound(scoped in SoundRecord sound)
    {
        var writer = new NetWriter(24);
        sound.Write(ref writer);
        Add(writer.Written);
    }

    public void AddMessage(int index, scoped ReadOnlySpan<byte> data)
    {
        Add(index);
        Add(data.Length);
        Add(data);
    }

    public void AddClassMessage(int classNumber, Vector3 point, scoped ReadOnlySpan<byte> data)
    {
        Add(classNumber);
        Add(MemoryMarshal.AsBytes(new ReadOnlySpan<Vector3>(in point)));
        Add(data.Length);
        Add(data);
    }
}

/// <summary>An update's digest as one side saw it: the client, the world's number, the update's place in that world, its tick.</summary>
public readonly record struct UpdateDigestRecord(int Client, int World, int Update, int Tick, ulong Digest);
