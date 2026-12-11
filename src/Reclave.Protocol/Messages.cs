namespace Reclave.Protocol;

/// <summary>
/// Message types (docs/architecture.md §Протокол). Our own numbers: the protocol keeps the
/// original's meaning, not its bytes (Р5). Stage 1 carries the session up to the object updates;
/// controls, client variables, chat, rcon, pause and the client registry come with later stages.
/// The numbers of <see cref="Hello"/> and <see cref="Reject"/> never change: a client of another
/// schema must read its refusal (protocol 6).
/// </summary>
[WireFormat]
public enum MessageType : byte
{
    None = 0,

    /// <summary>→ server: the schema hash, build, client variables (the original's connect).</summary>
    Hello = 1,

    /// <summary>→ server: the client has loaded the world's resources (0x1B).</summary>
    Loaded = 2,

    /// <summary>→ server: control records not sent yet (1): a count, then the records; the engine reads them.</summary>
    Controls = 3,

    /// <summary>→ server: client variables that changed (2, 0x17): NAME, MODEL, RATE, UPDATEDIVIDE…</summary>
    ClientVars = 4,

    /// <summary>→ server: a chat line, to everyone or the team (0x1A, say / say_team).</summary>
    Say = 5,

    /// <summary>→ server: an rcon command with its password (0x13).</summary>
    Command = 6,

    /// <summary>→ server: команда игрового окна, автор определяется сессией, без rcon-пароля.</summary>
    GameCommand = 7,

    /// <summary>
    /// → server: the digest of what the client holds after the update the server asked about
    /// (<see cref="DigestRequest"/>, #101): the world's number, the update's number, the digest.
    /// </summary>
    Digest = 8,

    /// <summary>
    /// → server: the number of <see cref="Challenge"/> back (ReviewV9 N9-1). Only a client that receives
    /// at its address can send it, so a forged source never gets Welcome, the world or a place.
    /// </summary>
    ChallengeAnswer = 9,

    /// <summary>→ client: accepted, the client's number, server name and game type ("GameName;WorldPath").</summary>
    Welcome = 16,

    /// <summary>→ client: refused, with the reason; the server closes the connection.</summary>
    Reject = 17,

    /// <summary>→ client: a new world: object slots, resource count, name (0x10). Starts every world load.</summary>
    World = 18,

    /// <summary>→ client: (number, class, name) of world resources (0x14, many per message).</summary>
    Resources = 19,

    /// <summary>
    /// → client: one server update (3): header, object records, the tick's sounds and the net
    /// messages to objects (index, length, bytes).
    /// </summary>
    Update = 20,

    /// <summary>→ client: the world is sent, load its resources (0x1C); the hashes of their files.</summary>
    Precache = 21,

    /// <summary>→ client: the client is in the game (0x15).</summary>
    EnterGame = 22,

    /// <summary>→ client: a channel of the client's registry, whole (0x16); the engine writes it.</summary>
    RegistryDelta = 23,

    /// <summary>→ client: the server stopped or started ticking (0x1D): a boolean.</summary>
    Pause = 24,

    /// <summary>→ client: a line for its console (0x13): an echo, chat, an rcon answer.</summary>
    Console = 25,

    /// <summary>
    /// → client: answer with the digest of what you hold after the next update (#101); the number the
    /// server gives that update. It goes right before that update, in the same transport message.
    /// </summary>
    DigestRequest = 26,

    /// <summary>→ client: answer Hello with this number (<see cref="ChallengeAnswer"/>) before you are welcomed.</summary>
    Challenge = 27,

    /// <summary>Either way: the sender closes the connection, with a reason.</summary>
    Disconnect = 32,
}

/// <summary>Why the server refused a client. The numbers never change, like Reject's layout.</summary>
[WireFormat]
public enum RejectReason : byte
{
    Other = 0,

    /// <summary>The client's schema hash is not the server's: another version of the game.</summary>
    Schema = 1,

    // 2 was DataMismatch until protocol 5: the client finds other data itself (World, Precache).
    ServerFull = 3,
}

/// <summary>
/// Framing of protocol messages inside a transport message: <c>[u8 type][u32 length][data]</c>, one
/// or more in a row, like the original's CNetMsgPack (analysis/engine/network.md §Упаковка) without
/// its 250-byte limit. The framing never changes: a client of another schema must still read Reject.
/// </summary>
[WireFormat]
public static class MessageFrame
{
    /// <summary>Starts a message; returns where its length goes, for <see cref="End"/>.</summary>
    public static int Begin(ref NetWriter writer, MessageType type)
    {
        writer.WriteByte((byte)type);
        return writer.Reserve(4);
    }

    /// <summary>Fills in the length of the message <see cref="Begin"/> started.</summary>
    public static void End(ref NetWriter writer, int lengthAt) => writer.PatchUInt32(lengthAt, (uint)(writer.Length - lengthAt - 4));

    /// <summary>A message without data.</summary>
    public static void WriteEmpty(ref NetWriter writer, MessageType type) => End(ref writer, Begin(ref writer, type));

    /// <summary>The next message of a transport message; false at its end.</summary>
    public static bool TryRead(ref NetReader reader, out MessageType type, out ReadOnlySpan<byte> data)
    {
        if (reader.End)
        {
            type = MessageType.None;
            data = default;
            return false;
        }

        type = (MessageType)reader.ReadByte();
        var length = reader.ReadUInt32();
        data = length <= (uint)reader.Remaining ? reader.ReadBytes((int)length) : throw new ProtocolException($"Message {type} is longer than its packet.");
        return true;
    }
}

/// <summary>
/// The client's first message: the schema hash first — the server reads it alone and refuses a client
/// of another schema before it reads the rest, so those eight bytes are the one part of Hello that
/// never changes (protocol 6, docs/architecture.md §Протокол) — then the build and the client's
/// variables.
/// </summary>
[WireFormat]
public sealed record Hello(ulong Schema, string Build, IReadOnlyList<KeyValuePair<string, string>> Variables)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Hello);
        writer.WriteUInt64(Schema);
        writer.WriteString(Build);
        writer.WriteVarUInt32((uint)Variables.Count);
        foreach (var (key, value) in Variables)
        {
            writer.WriteString(key);
            writer.WriteString(value);
        }

        MessageFrame.End(ref writer, at);
    }

    /// <summary>The schema hash alone, whatever follows it.</summary>
    public static ulong ReadSchema(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        return reader.ReadUInt64();
    }

    public static Hello Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var schema = reader.ReadUInt64();
        var build = reader.ReadString();
        var count = reader.ReadVarUInt32();
        var variables = new List<KeyValuePair<string, string>>();
        for (var i = 0; i < count; i++)
        {
            variables.Add(new KeyValuePair<string, string>(reader.ReadString(), reader.ReadString()));
        }

        return reader.End ? new Hello(schema, build, variables) : throw new ProtocolException($"{reader.Remaining} bytes after Hello.");
    }
}

/// <summary>
/// The server's random number for a Hello (ReviewV9 N9-1); <see cref="ChallengeAnswer"/> carries it back.
/// </summary>
[WireFormat]
public sealed record Challenge(ulong Value)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Challenge);
        writer.WriteUInt64(Value);
        MessageFrame.End(ref writer, at);
    }

    public static Challenge Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var value = reader.ReadUInt64();
        return reader.End ? new Challenge(value) : throw new ProtocolException($"{reader.Remaining} bytes after Challenge.");
    }
}

/// <summary>The client's copy of the server's <see cref="Challenge"/>.</summary>
[WireFormat]
public sealed record ChallengeAnswer(ulong Value)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.ChallengeAnswer);
        writer.WriteUInt64(Value);
        MessageFrame.End(ref writer, at);
    }

    public static ChallengeAnswer Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var value = reader.ReadUInt64();
        return reader.End ? new ChallengeAnswer(value) : throw new ProtocolException($"{reader.Remaining} bytes after ChallengeAnswer.");
    }
}

/// <summary>The server took the client: its number, the server's name and the game type.</summary>
[WireFormat]
public sealed record Welcome(int ClientId, string ServerName, string GameType)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Welcome);
        writer.WriteVarInt32(ClientId);
        writer.WriteString(ServerName);
        writer.WriteString(GameType);
        MessageFrame.End(ref writer, at);
    }

    public static Welcome Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var welcome = new Welcome(reader.ReadVarInt32(), reader.ReadString(), reader.ReadString());
        return reader.End ? welcome : throw new ProtocolException($"{reader.Remaining} bytes after Welcome.");
    }
}

/// <summary>
/// The server refused the client; the layout never changes, like Hello's schema hash. A server of
/// another build may send more after it, and its reason is still read: the one message that lets
/// bytes follow.
/// </summary>
[WireFormat]
public sealed record Reject(RejectReason Reason, string Text)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Reject);
        writer.WriteByte((byte)Reason);
        writer.WriteString(Text);
        MessageFrame.End(ref writer, at);
    }

    public static Reject Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        return new Reject((RejectReason)reader.ReadByte(), reader.ReadString());
    }
}

/// <summary>Why a side closes the connection.</summary>
[WireFormat]
public sealed record Disconnect(string Reason)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Disconnect);
        writer.WriteString(Reason);
        MessageFrame.End(ref writer, at);
    }

    public static Disconnect Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var disconnect = new Disconnect(reader.ReadString());
        return reader.End ? disconnect : throw new ProtocolException($"{reader.Remaining} bytes after Disconnect.");
    }
}

/// <summary>
/// A new world: the size of the object table, how many resources follow, its name, the server's
/// number for it, which <see cref="Loaded"/> gives back, and the hash of its .xw file — the client
/// checks it against its own file and leaves when it differs (protocol 6).
/// </summary>
[WireFormat]
public sealed record WorldInfo(int ObjectSlots, int ResourceCount, string Name, int Number, ulong WorldHash)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.World);
        writer.WriteVarInt32(ObjectSlots);
        writer.WriteVarInt32(ResourceCount);
        writer.WriteString(Name);
        writer.WriteVarInt32(Number);
        writer.WriteUInt64(WorldHash);
        MessageFrame.End(ref writer, at);
    }

    public static WorldInfo Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var info = new WorldInfo(reader.ReadVarInt32(), reader.ReadVarInt32(), reader.ReadString(), reader.ReadVarInt32(), reader.ReadUInt64());
        return reader.End ? info : throw new ProtocolException($"{reader.Remaining} bytes after World.");
    }
}

/// <summary>The hash of a file under Sbz1 (its relative path), as both sides read it.</summary>
public readonly record struct FileHash(string Path, ulong Hash);

/// <summary>
/// The world is sent, load its resources (0x1C): how many of the world's resources it covers and the
/// hashes of the files the shared code reads for them — models, animations, the worlds of prefabs
/// and paths. The client checks them against its own files before it answers Loaded and leaves
/// naming the file that differs (protocol 6).
/// </summary>
[WireFormat]
public static class PrecacheMessage
{
    public static void Write(ref NetWriter writer, int resources, IReadOnlyList<FileHash> files)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Precache);
        writer.WriteVarInt32(resources);
        writer.WriteVarUInt32((uint)files.Count);
        foreach (var file in files)
        {
            writer.WriteString(file.Path);
            writer.WriteUInt64(file.Hash);
        }

        MessageFrame.End(ref writer, at);
    }

    public static (int Resources, List<FileHash> Files) Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var resources = reader.ReadVarInt32();
        var count = reader.ReadVarUInt32();
        var files = new List<FileHash>();
        for (var i = 0u; i < count; i++)
        {
            files.Add(new FileHash(reader.ReadString(), reader.ReadUInt64()));
        }

        return reader.End ? (resources, files) : throw new ProtocolException($"{reader.Remaining} bytes after Precache.");
    }
}

/// <summary>
/// The client loaded the world of that number (the answer to Precache, the original's 0x1B). The
/// number lets the server tell an answer about a world it has left — one that crossed a world change
/// on the way — from the answer about the world it waits for (protocol 5).
/// </summary>
[WireFormat]
public sealed record Loaded(int WorldNumber)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Loaded);
        writer.WriteVarInt32(WorldNumber);
        MessageFrame.End(ref writer, at);
    }

    public static Loaded Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var loaded = new Loaded(reader.ReadVarInt32());
        return reader.End ? loaded : throw new ProtocolException($"{reader.Remaining} bytes after Loaded.");
    }
}

/// <summary>
/// The server asks for the digest of what the client holds once it applies the update that follows
/// (#101): <paramref name="Update"/> is that update's number in the world, counted from 1 as the
/// server counts them; the client gives it back in <see cref="DigestAnswer"/>.
/// </summary>
[WireFormat]
public readonly record struct DigestRequest(int Update)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.DigestRequest);
        writer.WriteVarInt32(Update);
        MessageFrame.End(ref writer, at);
    }

    public static DigestRequest Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var request = new DigestRequest(reader.ReadVarInt32());
        return reader.End ? request : throw new ProtocolException($"{reader.Remaining} bytes after DigestRequest.");
    }
}

/// <summary>
/// The client's answer to <see cref="DigestRequest"/> (#101): the world's number, the update's number
/// from the request and the digest of what the client holds after it (UpdateDigest of Reclave.Engine).
/// </summary>
[WireFormat]
public readonly record struct DigestAnswer(int WorldNumber, int Update, ulong Digest)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Digest);
        writer.WriteVarInt32(WorldNumber);
        writer.WriteVarInt32(Update);
        writer.WriteUInt64(Digest);
        MessageFrame.End(ref writer, at);
    }

    public static DigestAnswer Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var answer = new DigestAnswer(reader.ReadVarInt32(), reader.ReadVarInt32(), reader.ReadUInt64());
        return reader.End ? answer : throw new ProtocolException($"{reader.Remaining} bytes after Digest.");
    }
}

/// <summary>One resource of the world under the number both sides use (the original's 0x14 ResourceID).</summary>
public readonly record struct ResourceEntry(int Number, byte Class, string Name);

/// <summary>Resources of the world, a batch at a time.</summary>
[WireFormat]
public static class ResourcesMessage
{
    public static void Write(ref NetWriter writer, ReadOnlySpan<ResourceEntry> entries)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Resources);
        writer.WriteVarUInt32((uint)entries.Length);
        foreach (var entry in entries)
        {
            writer.WriteVarInt32(entry.Number);
            writer.WriteByte(entry.Class);
            writer.WriteString(entry.Name);
        }

        MessageFrame.End(ref writer, at);
    }

    public static List<ResourceEntry> Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var count = reader.ReadVarUInt32();
        var entries = new List<ResourceEntry>();
        for (var i = 0; i < count; i++)
        {
            entries.Add(new ResourceEntry(reader.ReadVarInt32(), reader.ReadByte(), reader.ReadString()));
        }

        return reader.End ? entries : throw new ProtocolException($"{reader.Remaining} bytes after Resources.");
    }
}

/// <summary>
/// The header of an update (the original's 11 bytes, analysis/engine/network.md §Кадр дельт): the
/// server tick it shows, how many ticks it covers (up to 40), the number of the last control record
/// the server took (<see cref="NoControl"/> — none in this world yet) and the remainder of the
/// client's record queue after the last frame it cut, in ms (≤ 0: minus the time from that record to
/// the end of its frame) — both in every update, so frames without records move the remainder alone
/// (protocol 3). Object records follow; they belong to the engine.
/// </summary>
[WireFormat]
public readonly record struct UpdateHeader(int Tick, int Ticks, int LastControl, int ControlRemainder)
{
    public const int NoControl = 0xFFFF;

    public const int MaxTicks = 40;

    public void Write(ref NetWriter writer)
    {
        writer.WriteInt32(Tick);
        writer.WriteByte((byte)Math.Clamp(Ticks, 0, MaxTicks));
        writer.WriteUInt16((ushort)LastControl);
        writer.WriteInt16((short)Math.Clamp(ControlRemainder, short.MinValue, short.MaxValue));
    }

    public static UpdateHeader Read(ref NetReader reader) =>
        new(reader.ReadInt32(), reader.ReadByte(), reader.ReadUInt16(), reader.ReadInt16());
}

/// <summary>
/// A sound of the ticks an update covers (the original's messages 5 and 6, analysis/engine/sound.md
/// §Сеть): the world resource, the volume ×255, the mode — 0 at a place, 1 everywhere, 2 along a
/// segment — and whole-unit position and, for mode 2, direction. Updates carry them after the object
/// records, a count first.
/// </summary>
[WireFormat]
public readonly record struct SoundRecord(ushort Sound, byte Volume, sbyte Mode, short X, short Y, short Z, short DirectionX = 0, short DirectionY = 0, short DirectionZ = 0)
{
    /// <summary>The mode that carries a direction.</summary>
    public const int Segment = 2;

    public void Write(ref NetWriter writer)
    {
        writer.WriteUInt16(Sound);
        writer.WriteByte(Volume);
        writer.WriteSByte(Mode);
        writer.WriteInt16(X);
        writer.WriteInt16(Y);
        writer.WriteInt16(Z);
        if (Mode == Segment)
        {
            writer.WriteInt16(DirectionX);
            writer.WriteInt16(DirectionY);
            writer.WriteInt16(DirectionZ);
        }
    }

    public static SoundRecord Read(ref NetReader reader)
    {
        var sound = reader.ReadUInt16();
        var volume = reader.ReadByte();
        var mode = reader.ReadSByte();
        var (x, y, z) = (reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16());
        return mode == Segment
            ? new SoundRecord(sound, volume, mode, x, y, z, reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16())
            : new SoundRecord(sound, volume, mode, x, y, z);
    }
}

/// <summary>
/// What a server tells a LAN search (the original's answer to the broadcast: Name, Game, Map, Cl,
/// MaxCl; analysis/engine/network.md §Список серверов), without a connection: its schema hash first,
/// so a client of another one still tells "incompatible" from garbage, then the name, the game type,
/// the world, the clients now (the original never updated Cl, the remake does — Р15) and their limit.
/// The request is four bytes of its own.
/// </summary>
[WireFormat]
public sealed record ServerInfo(ulong Schema, string Name, string GameType, string World, int Clients, int MaxClients)
{
    private static ReadOnlySpan<byte> RequestMark => "OE?1"u8;

    private static ReadOnlySpan<byte> AnswerMark => "OE!1"u8;

    /// <summary>The bytes of a search request.</summary>
    public static byte[] Request() => RequestMark.ToArray();

    public static bool IsRequest(ReadOnlySpan<byte> data) => data.SequenceEqual(RequestMark);

    public byte[] ToBytes()
    {
        var writer = new NetWriter(64);
        writer.WriteBytes(AnswerMark);
        writer.WriteUInt64(Schema);
        writer.WriteString(Name);
        writer.WriteString(GameType);
        writer.WriteString(World);
        writer.WriteVarInt32(Clients);
        writer.WriteVarInt32(MaxClients);
        return writer.Written.ToArray();
    }

    /// <summary>The schema hash of an answer, whatever follows it; false for bytes that are no answer.</summary>
    public static bool TryReadSchema(ReadOnlySpan<byte> data, out ulong schema)
    {
        schema = 0;
        if (data.Length < AnswerMark.Length + 8 || !data[..AnswerMark.Length].SequenceEqual(AnswerMark))
        {
            return false;
        }

        var reader = new NetReader(data[AnswerMark.Length..]);
        schema = reader.ReadUInt64();
        return true;
    }

    /// <summary>An answer of this schema; a broken one is a <see cref="ProtocolException"/>.</summary>
    public static ServerInfo Read(ReadOnlySpan<byte> data)
    {
        if (!TryReadSchema(data, out _))
        {
            throw new ProtocolException("Not a server's answer.");
        }

        var reader = new NetReader(data[AnswerMark.Length..]);
        var info = new ServerInfo(reader.ReadUInt64(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadVarInt32(), reader.ReadVarInt32());
        return reader.End ? info : throw new ProtocolException($"{reader.Remaining} bytes after a server's answer.");
    }
}

/// <summary>Client variables that changed (the original's 2 and 0x17): name and value each.</summary>
[WireFormat]
public sealed record ClientVars(IReadOnlyList<KeyValuePair<string, string>> Variables)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.ClientVars);
        writer.WriteVarUInt32((uint)Variables.Count);
        foreach (var (key, value) in Variables)
        {
            writer.WriteString(key);
            writer.WriteString(value);
        }

        MessageFrame.End(ref writer, at);
    }

    public static ClientVars Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var count = reader.ReadVarUInt32();
        var variables = new List<KeyValuePair<string, string>>();
        for (var i = 0u; i < count; i++)
        {
            variables.Add(new KeyValuePair<string, string>(reader.ReadString(), reader.ReadString()));
        }

        return reader.End ? new ClientVars(variables) : throw new ProtocolException($"{reader.Remaining} bytes after ClientVars.");
    }
}

/// <summary>A chat line (the original's 0x1A): its text, and whether it is for the team only.</summary>
[WireFormat]
public sealed record Say(string Text, bool Team)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Say);
        writer.WriteString(Text);
        writer.WriteBoolean(Team);
        MessageFrame.End(ref writer, at);
    }

    public static Say Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var say = new Say(reader.ReadString(), reader.ReadBoolean());
        return reader.End ? say : throw new ProtocolException($"{reader.Remaining} bytes after Say.");
    }
}

/// <summary>An rcon command (the original's 0x13 to the server): the password and the command line.</summary>
[WireFormat]
public sealed record Command(string Password, string Text)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Command);
        writer.WriteString(Password);
        writer.WriteString(Text);
        MessageFrame.End(ref writer, at);
    }

    public static Command Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var command = new Command(reader.ReadString(), reader.ReadString());
        return reader.End ? command : throw new ProtocolException($"{reader.Remaining} bytes after Command.");
    }
}

/// <summary>Команда кампании от клиента; не даёт доступа к консоли сервера.</summary>
[WireFormat]
public sealed record GameCommand(string Text)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.GameCommand);
        writer.WriteString(Text);
        MessageFrame.End(ref writer, at);
    }

    public static GameCommand Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var command = new GameCommand(reader.ReadString());
        return reader.End ? command : throw new ProtocolException($"{reader.Remaining} bytes after GameCommand.");
    }
}

/// <summary>A line for the client's console (the original's 0x13 to the client).</summary>
[WireFormat]
public sealed record ConsoleText(string Text)
{
    public void Write(ref NetWriter writer)
    {
        var at = MessageFrame.Begin(ref writer, MessageType.Console);
        writer.WriteString(Text);
        MessageFrame.End(ref writer, at);
    }

    public static ConsoleText Read(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var text = new ConsoleText(reader.ReadString());
        return reader.End ? text : throw new ProtocolException($"{reader.Remaining} bytes after Console.");
    }
}
