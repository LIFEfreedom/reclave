using Reclave.Protocol;

namespace Reclave.Engine;

/// <summary>
/// The header of an object record in an update, <c>u16</c> (docs/architecture.md §Протокол): the
/// index in the low 11 bits and what follows. A record without <see cref="Alive"/> removes the
/// object. A <see cref="New"/> record carries the slot's generation and the class number, and its
/// deltas count from the zero state: a new object in an old slot is never taken for the old one.
/// The class state goes with a <c>u16</c> length, so a client without the class can skip it.
/// </summary>
[WireFormat]
public static class ObjectRecord
{
    public const int IndexMask = 0x7FF;

    /// <summary>The class state's delta follows (after the core's), as <c>u16</c> length and bytes.</summary>
    public const int HasState = 0x1000;

    /// <summary>The core's delta follows.</summary>
    public const int HasCore = 0x2000;

    /// <summary>A new object: <c>u16</c> generation and <c>u16</c> class number follow the header.</summary>
    public const int New = 0x4000;

    /// <summary>The object exists; without this bit the record removes it.</summary>
    public const int Alive = 0x8000;
}
