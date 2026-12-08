using System.Numerics;

namespace Reclave.Engine.Server;

/// <summary>
/// A net message to an object's copies on the clients (<see cref="ServerWorld.SendNetMessage"/>): the
/// object, its generation when the message was sent, and the bytes, the first of them its type
/// (a character's 0x23 — a voice line).
/// </summary>
public sealed record NetMessage(int Index, ushort Generation, byte[] Data, int Client = -1)
{
    /// <summary>Bytes a message carries at most.</summary>
    public const int MaxBytes = 255;
}

/// <summary>
/// A net message to a client class (<see cref="ServerWorld.SendClassMessage"/>; the server's +804,
/// GameWorld.dll 100B39B0): the class as its world resource <c>CLS:name</c>, the point it is about
/// and the bytes, the first of them its type (ClientDebris '@' — debris off a wall).
/// </summary>
public sealed record ClassMessage(int ClassNumber, Vector3 Point, byte[] Data)
{
    /// <summary>Bytes a message carries at most.</summary>
    public const int MaxBytes = NetMessage.MaxBytes;
}
