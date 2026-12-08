using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Protocol;

namespace Reclave.Engine;

/// <summary>
/// Kinds of control records (analysis/gameplay/character.md §Кадр управления,
/// analysis/engine/client.md §Ввод → кадр управления). Numbers are the original's.
/// </summary>
[WireFormat]
public enum ControlType : byte
{
    /// <summary>A command byte and up to three bytes of parameters (<see cref="ControlCommands"/>).</summary>
    Command = 0,

    /// <summary>The mask of pressed buttons, u32 (<see cref="ControlButtons"/>).</summary>
    Buttons = 1,

    /// <summary>A turn of the view: three int16 in 1/65 536 of a turn — 0, pitch, yaw.</summary>
    Look = 2,

    /// <summary>The move vector: three int16, 256 = full — forward, left, up.</summary>
    Move = 3,

    Summon = 5,
    Spawn = 6,
    ActivateItem = 7,
    SetPosition = 8,
    GuiPrevious = 9,
    GuiNext = 10,
    Challenge = 11,
    ChallengeQuick = 12,
    EndChallenge = 13,
    EquipRequestInfo = 14,
    EquipGetGroup = 15,
    EquipBuy = 16,
    EquipSell = 17,
    EquipSelectCharacter = 18,
    EquipFadeCharacter = 19,
    EquipCycleForward = 20,
    EquipCycleBackward = 21,
    DebugImpulse = 22,
    SaveGame = 23,
}

/// <summary>Buttons of a <see cref="ControlType.Buttons"/> record (GameWorld.dll 100E5970).</summary>
[Flags]
[WireFormat]
public enum ControlButtons : uint
{
    None = 0,
    Run = 0x1,
    Attack = 0x2,
    Jump = 0x4,
    Crouch = 0x8,
    Scores = 0x20,
    Attack2 = 0x40,
    Turbo = 0x80,
    Use = 0x100,
}

/// <summary>Commands of <see cref="ControlType.Command"/> records the character reads (GameClasses.dll 10134AD0).</summary>
[WireFormat]
public static class ControlCommands
{
    public const byte Noclip = 32;
    public const byte PhysicsLog = 33;
    public const byte GiveAll = 34;
    public const byte RpgDump = 35;
    public const byte Noclip2 = 44;
    public const byte NextWeapon = 50;
    public const byte PreviousWeapon = 51;
    public const byte Weapon = 52;
    public const byte NextItem = 53;
    public const byte PreviousItem = 54;
    public const byte SelfSummon = 55;
    public const byte Kill = 56;
    public const byte Option = 60;
    public const byte SkipInGameCutscene = 62;

    /// <summary>
    /// The remake's own (the original has none): the server tick the client shows, its low 24 bits in
    /// the three parameter bytes; the records after it were made while that tick was on screen. The
    /// server credits a block by it (docs/decisions.md, «Выбрано пользователем» 20).
    /// </summary>
    public const byte ShownTick = 64;
}

/// <summary>The data of a control record: at most 32 bytes.</summary>
[InlineArray(ControlRecord.MaxData)]
internal struct ControlData
{
    private byte _element;
}

/// <summary>
/// One control record (the original's 36-byte record: type, size, time, number, data). The time
/// is milliseconds since the previous record times TIMESCALE (at most 250) while the record waits in
/// a queue or travels to the server; in a <see cref="ControlFrame"/> it is the record's place in
/// its tick in 1/128. The number is the client's record counter, by which the server confirms what
/// it took and the client drops what is confirmed; the original's was a byte, the remake's has 16
/// bits, so a confirmation never meets a newer record of the same number.
/// </summary>
[WireFormat]
public struct ControlRecord : IEquatable<ControlRecord>
{
    /// <summary>Bytes of data a record carries at most.</summary>
    public const int MaxData = 32;

    /// <summary>The longest time a record can say, ms.</summary>
    public const int MaxTime = 250;

    private ControlData _data;

    public ControlRecord(ControlType type, ReadOnlySpan<byte> data, byte time = 0, ushort number = 0)
    {
        if (data.Length > MaxData)
        {
            throw new ArgumentOutOfRangeException(nameof(data), $"A control record carries at most {MaxData} bytes.");
        }

        Type = type;
        Size = (byte)data.Length;
        Time = time;
        Number = number;
        data.CopyTo(Bytes(ref _data));
    }

    public ControlType Type { get; }

    /// <summary>Bytes of data.</summary>
    public byte Size { get; }

    /// <summary>Ms since the previous record, or the place in the tick in 1/128 inside a frame.</summary>
    public byte Time { get; set; }

    public ushort Number { get; set; }

    /// <summary>Bytes the record takes on the wire and in a frame: four of header and its data.</summary>
    public readonly int Length => 4 + Size;

    /// <summary>A command with up to three bytes of parameters.</summary>
    public static ControlRecord Command(byte command, ReadOnlySpan<byte> parameters = default)
    {
        Span<byte> data = stackalloc byte[1 + parameters.Length];
        data[0] = command;
        parameters.CopyTo(data[1..]);
        return new ControlRecord(ControlType.Command, data);
    }

    /// <summary>The mask of pressed buttons.</summary>
    public static ControlRecord Buttons(ControlButtons buttons)
    {
        Span<byte> data = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)buttons);
        return new ControlRecord(ControlType.Buttons, data);
    }

    /// <summary>A turn of the view in 1/65 536 of a turn (the original sends 0, −dy·speed, dx·speed).</summary>
    public static ControlRecord Look(short x, short pitch, short yaw) => Shorts(ControlType.Look, x, pitch, yaw);

    /// <summary>The move vector, each axis cut to [−1, 1] and sent as 1/256 (GameWorld.dll 100E5400).</summary>
    public static ControlRecord Move(Vector3 move) => Shorts(
        ControlType.Move,
        (short)(Math.Clamp(move.X, -1, 1) * 256),
        (short)(Math.Clamp(move.Y, -1, 1) * 256),
        (short)(Math.Clamp(move.Z, -1, 1) * 256));

    /// <summary>Движение в формате кадра без ограничения пользовательского ввода по модулю (ИИ).</summary>
    public static ControlRecord Move(short forward, short left, short up) => Shorts(ControlType.Move, forward, left, up);

    /// <summary>A byte of data.</summary>
    public readonly byte this[int offset] => offset < Size ? ReadOnlyBytes(in _data)[offset] : throw new ArgumentOutOfRangeException(nameof(offset));

    /// <summary>The data as a copy.</summary>
    public readonly byte[] DataArray() => ReadOnlyBytes(in _data)[..Size].ToArray();

    /// <summary>A little-endian int16 of the data.</summary>
    public readonly short Int16(int offset) => BinaryPrimitives.ReadInt16LittleEndian(ReadOnlyBytes(in _data).Slice(offset, 2));

    /// <summary>A little-endian u32 of the data.</summary>
    public readonly uint UInt32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(ReadOnlyBytes(in _data).Slice(offset, 4));

    /// <summary>Three int16 of the data as a vector (look and move records).</summary>
    public readonly Vector3 Int16Vector => new(Int16(0), Int16(2), Int16(4));

    /// <summary>Writes the record as the wire carries it: type, size, time, number (u16), data.</summary>
    public readonly void Write(ref NetWriter writer)
    {
        writer.WriteByte((byte)Type);
        writer.WriteByte(Size);
        writer.WriteByte(Time);
        writer.WriteUInt16(Number);
        for (var i = 0; i < Size; i++)
        {
            writer.WriteByte(ReadOnlyBytes(in _data)[i]);
        }
    }

    /// <summary>Reads a record <see cref="Write"/> wrote.</summary>
    public static ControlRecord Read(ref NetReader reader)
    {
        var type = (ControlType)reader.ReadByte();
        var size = reader.ReadByte();
        var time = reader.ReadByte();
        var number = reader.ReadUInt16();
        if (size > MaxData)
        {
            throw new ProtocolException($"A control record of {size} bytes.");
        }

        return new ControlRecord(type, reader.ReadBytes(size), time, number);
    }

    public static bool operator ==(ControlRecord left, ControlRecord right) => left.Equals(right);

    public static bool operator !=(ControlRecord left, ControlRecord right) => !left.Equals(right);

    public readonly bool Equals(ControlRecord other) =>
        Type == other.Type && Size == other.Size && Time == other.Time && Number == other.Number
        && ReadOnlyBytes(in _data)[..Size].SequenceEqual(ReadOnlyBytes(in other._data)[..Size]);

    public override readonly bool Equals(object? obj) => obj is ControlRecord other && Equals(other);

    public override readonly int GetHashCode() => HashCode.Combine(Type, Size, Time, Number);

    public override readonly string ToString() => $"{Type} #{Number} t{Time} [{Convert.ToHexString(ReadOnlyBytes(in _data)[..Size])}]";

    private static ControlRecord Shorts(ControlType type, short a, short b, short c)
    {
        Span<byte> data = stackalloc byte[6];
        BinaryPrimitives.WriteInt16LittleEndian(data, a);
        BinaryPrimitives.WriteInt16LittleEndian(data[2..], b);
        BinaryPrimitives.WriteInt16LittleEndian(data[4..], c);
        return new ControlRecord(type, data);
    }

    private static Span<byte> Bytes(ref ControlData data) => MemoryMarshal.CreateSpan(ref Unsafe.As<ControlData, byte>(ref data), MaxData);

    private static ReadOnlySpan<byte> ReadOnlyBytes(ref readonly ControlData data) =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<ControlData, byte>(ref Unsafe.AsRef(in data)), MaxData);
}

/// <summary>
/// About 0.05 s of control records for one refresh of a character (the original's control frame,
/// CPlayer+24): each record's time is its place in the tick in 1/128. The server builds one from a
/// player's queue for every refresh of the player's object, the client builds the same frames from
/// its unconfirmed records when it predicts — with the same <see cref="ControlQueue.Slice"/>.
/// </summary>
public sealed class ControlFrame
{
    /// <summary>Bytes of records a frame holds (the original's 248).</summary>
    public const int MaxBytes = 248;

    private readonly List<ControlRecord> _records = [];

    public IReadOnlyList<ControlRecord> Records => _records;

    public int Count => _records.Count;

    /// <summary>Bytes the records take.</summary>
    public int Bytes { get; private set; }

    /// <summary>The number of the last record, or −1 for an empty frame.</summary>
    public int LastNumber => _records.Count > 0 ? _records[^1].Number : -1;

    public ControlRecord this[int index] => _records[index];

    public void Clear()
    {
        _records.Clear();
        Bytes = 0;
    }

    /// <summary>Appends a record; false when it would not fit.</summary>
    public bool TryAdd(in ControlRecord record)
    {
        if (Bytes + record.Length > MaxBytes)
        {
            return false;
        }

        _records.Add(record);
        Bytes += record.Length;
        return true;
    }
}

/// <summary>
/// A ring of control records (the original's queue of 240, the client's +1820 and CPlayer+20 of
/// the server; GameWorld.dll 100D6210, 100D62E0, 100D64D0, 100D66C0). The client numbers the records
/// it adds, sends them and drops them once the server confirms them; the server takes frames of
/// 0.05 s from the front. Both cut frames with <see cref="Slice"/> from the same remainder in whole
/// milliseconds — the original kept a double on the client and whole ms on the server, and the
/// places of records could differ by 2–3/128 (docs/architecture.md §Клиент, «Ввод»).
/// </summary>
public sealed class ControlQueue
{
    /// <summary>Records a queue keeps at most.</summary>
    public const int Capacity = 240;

    /// <summary>No record: the number the counter skips and a confirmation of nothing sends.</summary>
    public const int NoNumber = 0xFFFF;

    /// <summary>A frame's length, ms.</summary>
    public const int FrameMs = 50;

    private readonly ControlRecord[] _records = new ControlRecord[Capacity];
    private int _first;
    private int _count;
    private int _unsent;
    private ushort _nextNumber;
    private int _acknowledged = NoNumber;

    /// <summary>Records in the queue.</summary>
    public int Count => _count;

    /// <summary>Records added and not yet sent (client).</summary>
    public int Unsent => _count - _unsent;

    /// <summary>The number of the record the server confirmed last, <see cref="NoNumber"/> before one.</summary>
    public int Acknowledged => _acknowledged;

    /// <summary>
    /// Ms of the next frame before its first record, ≤ 0 as frames leave it: minus the time from the
    /// last record taken to the end of its frame. The server sends it with the number of the last
    /// record it took; the client predicts on from it.
    /// </summary>
    public int Remainder { get; set; }

    /// <summary>The time of all records in the queue, ms.</summary>
    public int Milliseconds { get; private set; }

    /// <summary>
    /// The server tick of the last update the client applied, −1 before one (client): what its screen
    /// shows, the tick its input stamps records with (<see cref="ControlCommands.ShownTick"/>).
    /// </summary>
    public int ShownTick { get; set; } = -1;

    public ControlRecord this[int index] => index >= 0 && index < _count ? _records[(_first + index) % Capacity] : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>
    /// Adds a record with the next number (client, 100D6210); false when the queue is full. Numbers
    /// wrap at <see cref="NoNumber"/>, which is never given.
    /// </summary>
    public bool Add(ControlRecord record, out ushort number)
    {
        number = _nextNumber;
        record.Number = _nextNumber;
        if (!Append(record))
        {
            return false;
        }

        _nextNumber = (ushort)(_nextNumber == NoNumber - 1 ? 0 : _nextNumber + 1);
        return true;
    }

    /// <summary>Adds a record as it came, number and all (server); false when the queue is full.</summary>
    public bool Append(in ControlRecord record)
    {
        if (_count == Capacity)
        {
            return false;
        }

        _records[(_first + _count) % Capacity] = record;
        _count++;
        Milliseconds += record.Time;
        return true;
    }

    /// <summary>The records not sent yet, marked sent (client, 100D66C0).</summary>
    /// <remarks>
    /// Walked by value (archive issue #242): a frame with records took an iterator before. Each step
    /// marks its record sent, as the iterator did.
    /// </remarks>
    public UnsentRecords TakeUnsent() => new(this);

    /// <summary>What <see cref="TakeUnsent"/> walks.</summary>
    public readonly record struct UnsentRecords(ControlQueue Queue) : IEnumerable<ControlRecord>
    {
        public Enumerator GetEnumerator() => new(Queue);

        IEnumerator<ControlRecord> IEnumerable<ControlRecord>.GetEnumerator() => GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Takes the next unsent record on each step.</summary>
    public struct Enumerator(ControlQueue queue) : IEnumerator<ControlRecord>
    {
        public ControlRecord Current { get; private set; }

        readonly object System.Collections.IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (queue._unsent >= queue._count)
            {
                return false;
            }

            Current = queue[queue._unsent++];
            return true;
        }

        public readonly void Reset() => throw new NotSupportedException();

        public readonly void Dispose() { }
    }

    /// <summary>
    /// The server took records up to <paramref name="number"/> and its queue has
    /// <paramref name="remainder"/> ms left (client, 100D64D0): those records go and prediction goes
    /// on from the remainder. The server says so in every update — a frame without records (one
    /// record longer than a frame) moves the remainder, not the number — so the number it confirmed
    /// last only takes the remainder; a number the queue does not hold changes nothing. The original
    /// confirmed only frames with records, and the client repeated an empty one over a mirror that
    /// had it already (Р15).
    /// </summary>
    public bool Acknowledge(int number, int remainder)
    {
        if (number == NoNumber)
        {
            return false;
        }

        if (number == _acknowledged)
        {
            Remainder = remainder;
            return true;
        }

        for (var i = 0; i < _count; i++)
        {
            if (this[i].Number != number)
            {
                continue;
            }

            DropFront(i + 1);
            Remainder = remainder;
            _acknowledged = number;
            return true;
        }

        return false;
    }

    /// <summary>Forgets every record, the remainder and the tick shown: a new world.</summary>
    public void Clear()
    {
        _first = 0;
        _count = 0;
        _unsent = 0;
        _acknowledged = NoNumber;
        Milliseconds = 0;
        Remainder = 0;
        ShownTick = -1;
    }

    /// <summary>
    /// How many frames the server could cut now, at most <paramref name="max"/>: while the records
    /// left reach past the end of the next frame, as <see cref="TakeFrame"/> would take them, without
    /// taking any (<paramref name="frame"/> is only worked in).
    /// </summary>
    public int FramesReady(ControlFrame frame, int max)
    {
        var milliseconds = Milliseconds;
        var remainder = Remainder;
        var start = 0;
        var frames = 0;
        while (frames < max && milliseconds + remainder > FrameMs)
        {
            var taken = Slice(start, remainder, frame, out remainder);
            for (var i = start; i < start + taken; i++)
            {
                milliseconds -= this[i].Time;
            }

            start += taken;
            frames++;
        }

        return frames;
    }

    /// <summary>
    /// Cuts the next frame from the front and takes its records out of the queue (server,
    /// 100D62E0); see <see cref="Slice"/>.
    /// </summary>
    public void TakeFrame(ControlFrame frame)
    {
        var taken = Slice(0, Remainder, frame, out var remainder);
        DropFront(taken);
        Remainder = remainder;
    }

    /// <summary>
    /// Cuts a frame of <see cref="FrameMs"/> from the records starting at <paramref name="start"/>
    /// and a remainder, without taking them (GameWorld.dll 100D62E0, GameClasses.dll 100326A0 — one
    /// code for the server and the client). A record goes in while the frame's used time plus its
    /// time stays under the frame; the used time never drops below 0, and the record's place is
    /// used·128/50. A record that does not fit, by time or by the frame's 248 bytes, starts the next
    /// frame. Stops after a record numbered <paramref name="stopAfter"/>. Returns how many records
    /// went in; <paramref name="remainder"/> becomes the used time minus the frame's length.
    /// </summary>
    public int Slice(int start, int remainder, ControlFrame frame, out int nextRemainder, int stopAfter = -1)
    {
        frame.Clear();
        var used = remainder;
        var taken = 0;
        for (var i = start; i < _count && used < FrameMs; i++)
        {
            var record = this[i];
            var at = used + record.Time;
            if (at >= FrameMs)
            {
                break;
            }

            var place = Math.Max(at, 0);
            var placed = record;
            placed.Time = (byte)(place * 128 / FrameMs);
            if (!frame.TryAdd(placed))
            {
                break;
            }

            used = place;
            taken++;
            if (record.Number == stopAfter)
            {
                break;
            }
        }

        nextRemainder = used - FrameMs;
        return taken;
    }

    private void DropFront(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Milliseconds -= _records[_first].Time;
            _records[_first] = default;
            _first = (_first + 1) % Capacity;
        }

        _count -= count;
        _unsent = Math.Max(0, _unsent - count);
    }
}

/// <summary>
/// The time of the next control record (the client's slot 253, GameWorld.dll 100C2870): whole ms
/// since the last record times TIMESCALE, the fraction kept for the next; a gap of more than 250 ms
/// is 250 and the clock starts again from now. The first record is 0. The host gives the time.
/// </summary>
public sealed class ControlClock
{
    private double _last;

    public byte Next(double now, float timeScale = 1)
    {
        if (_last == 0)
        {
            _last = now;
            return 0;
        }

        var ms = (now - _last) * timeScale * 1000.0;
        if (ms > ControlRecord.MaxTime)
        {
            _last = now;
            return ControlRecord.MaxTime;
        }

        var whole = Math.Floor(Math.Max(ms, 0));
        _last += whole / (timeScale * 1000.0);
        return (byte)whole;
    }

    /// <summary>
    /// The time a record made at <paramref name="now"/> would get, without making it: the
    /// prediction's tail up to now (the original's pseudo-record of type 255, cut to 0…250 ms).
    /// </summary>
    public int Peek(double now, float timeScale = 1) =>
        _last == 0 ? 0 : (int)Math.Min(ControlRecord.MaxTime, Math.Floor(Math.Max(0, (now - _last) * timeScale * 1000.0)));

    /// <summary>Starts again: the next record is 0 ms.</summary>
    public void Reset() => _last = 0;
}
