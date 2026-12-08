using System.Buffers.Binary;
using System.Numerics;
using Reclave.Protocol;

namespace Reclave.Game;

/// <summary>
/// The messages to the client class ClientDebris (GameClasses.dll 100D8E40 and 100D8DD0, read by
/// 100D9060; analysis/work/stage57/research-hits-blood-orphan.md §B): a type byte and raw float32
/// little-endian values, as the original packed them. The wire carries the length itself, so the
/// original's length byte is not part of the bytes here.
/// </summary>
[WireFormat]
public static class ClientDebris
{
    /// <summary>The client class the messages go to.</summary>
    public const string ClassName = "ClientDebris";

    /// <summary>'@': debris and sparks off a surface — the point, the plane's normal, the direction of the blow.</summary>
    public const byte Debris = 0x40;

    /// <summary>'A': the sparks of a shield's block at a point.</summary>
    public const byte Sparks = 0x41;

    /// <summary>The bytes of '@': point (+12 of the contact), plane normal (+120), direction — nine floats.</summary>
    public static byte[] DebrisMessage(Vector3 point, Vector3 normal, Vector3 direction)
    {
        var data = new byte[1 + (9 * 4)];
        data[0] = Debris;
        Write(data.AsSpan(1), point);
        Write(data.AsSpan(13), normal);
        Write(data.AsSpan(25), direction);
        return data;
    }

    /// <summary>The bytes of 'A': the point of the block — three floats.</summary>
    public static byte[] SparksMessage(Vector3 point)
    {
        var data = new byte[1 + (3 * 4)];
        data[0] = Sparks;
        Write(data.AsSpan(1), point);
        return data;
    }

    /// <summary>Reads '@'; false for another type or a short message.</summary>
    public static bool TryReadDebris(ReadOnlySpan<byte> data, out Vector3 point, out Vector3 normal, out Vector3 direction)
    {
        point = normal = direction = default;
        if (data.Length < 37 || data[0] != Debris)
        {
            return false;
        }

        point = Read(data[1..]);
        normal = Read(data[13..]);
        direction = Read(data[25..]);
        return true;
    }

    /// <summary>Reads 'A'; false for another type or a short message.</summary>
    public static bool TryReadSparks(ReadOnlySpan<byte> data, out Vector3 point)
    {
        point = default;
        if (data.Length < 13 || data[0] != Sparks)
        {
            return false;
        }

        point = Read(data[1..]);
        return true;
    }

    private static void Write(Span<byte> span, Vector3 value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(span, value.X);
        BinaryPrimitives.WriteSingleLittleEndian(span[4..], value.Y);
        BinaryPrimitives.WriteSingleLittleEndian(span[8..], value.Z);
    }

    private static Vector3 Read(ReadOnlySpan<byte> span) => new(
        BinaryPrimitives.ReadSingleLittleEndian(span),
        BinaryPrimitives.ReadSingleLittleEndian(span[4..]),
        BinaryPrimitives.ReadSingleLittleEndian(span[8..]));
}
