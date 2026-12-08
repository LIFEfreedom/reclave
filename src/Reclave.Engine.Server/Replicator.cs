using Reclave.Protocol;

namespace Reclave.Engine.Server;

/// <summary>Фактически записанная запись объекта, включая заголовок и удаление.</summary>
public readonly record struct ObjectDeltaMeasure(int Index, int ClassNumber, int Bytes, bool Deleted);

/// <summary>
/// What one client has of every object: generation, core and class state as the client knows them
/// (the original kept a mirror client per client, s+880). Records are written against it and it
/// takes their values as soon as they are written (Р4, Р7); the server never reads the client.
/// </summary>
internal sealed class ObjectMirror
{
    public ushort[] Generations { get; } = new ushort[WorldLimits.Objects];

    public ObjectCore[] Cores { get; } = new ObjectCore[WorldLimits.Objects];

    public byte[]?[] States { get; } = new byte[WorldLimits.Objects][];

    public int[] ClassNumbers { get; } = new int[WorldLimits.Objects];

    /// <summary>
    /// Places the server no longer knows about (#101, a resync): whatever the client holds there goes
    /// — a deletion when the client is not to have the place, a whole record when it is.
    /// </summary>
    public bool[] Unknown { get; } = new bool[WorldLimits.Objects];

    /// <summary>Places still <see cref="Unknown"/>.</summary>
    public int UnknownCount { get; private set; }

    public void Clear()
    {
        Array.Clear(Generations);
        Array.Clear(Cores);
        Array.Clear(States);
        Array.Clear(ClassNumbers);
        Array.Clear(Unknown);
        UnknownCount = 0;
    }

    /// <summary>
    /// Forgets what the client holds (#101: its digest differed): every place becomes unknown, so each
    /// object of interest goes whole again and every other place goes as a deletion.
    /// </summary>
    public void Forget()
    {
        Clear();
        Array.Fill(Unknown, true, 1, WorldLimits.Objects - 1);
        UnknownCount = WorldLimits.Objects - 1;
    }

    // A record for the place went: the client's copy there is known again.
    public void Known(int index)
    {
        if (Unknown[index])
        {
            Unknown[index] = false;
            UnknownCount--;
        }
    }
}

/// <summary>
/// Bytes built for one client by kind (#22, xdfdump net-measure): object records — changes of the core
/// (with the record's header), changes of the class state, new and returning objects whole,
/// deletions —, one-off sounds, messages to objects and to client classes, the registry, and every
/// byte built; <see cref="Other"/> is the rest — headers of updates, framing, loading, console lines.
/// </summary>
public readonly record struct TrafficBytes(long Core, long State, long Whole, long Deletions, long Sounds, long Messages, long Registry, long Total)
{
    public long Records => Core + State + Whole + Deletions;

    public long Other => Total - Records - Sounds - Messages - Registry;

    public static TrafficBytes operator -(TrafficBytes a, TrafficBytes b) =>
        new(a.Core - b.Core, a.State - b.State, a.Whole - b.Whole, a.Deletions - b.Deletions, a.Sounds - b.Sounds, a.Messages - b.Messages, a.Registry - b.Registry, a.Total - b.Total);

    public static TrafficBytes Subtract(TrafficBytes a, TrafficBytes b) => a - b;
}

// The running counts behind TrafficBytes.
internal sealed class TrafficCounter
{
    public long Core;
    public long State;
    public long Whole;
    public long Deletions;
    public long Sounds;
    public long Messages;
    public long Registry;
    public long Total;

    public TrafficBytes Snapshot() => new(Core, State, Whole, Deletions, Sounds, Messages, Registry, Total);
}

/// <summary>
/// Writes object records of an update: every object of interest (<see cref="SessionInterest"/>) is
/// compared with the client's mirror, and one that differs gets a record (docs/architecture.md
/// §Сервер, Р7); one the client has and is no longer to have goes as a deletion; NOUPDATE objects
/// never go. The client's own character goes first; the others follow from a rotating start, so no
/// index starves. The records stop at the byte budget and the rest wait for the next update with
/// their mirrors untouched. A child never goes before its parent: it waits until the parent is on
/// the client, later in the same update or in a later one. Each object goes as that client sees
/// it: with its flags for the client, and velocities only where they say so.
/// </summary>
internal static class Replicator
{
    private enum Outcome
    {
        Written,
        Same,
        WaitsForParent,
        OverBudget,
    }

    /// <summary>
    /// Appends records to <paramref name="writer"/>; <paramref name="start"/> is the index to begin
    /// with and becomes where the budget stopped. True when every object is up to date.
    /// </summary>
    [WireFormat]
    public static bool WriteRecords(ref NetWriter writer, ServerWorld world, ObjectMirror mirror, Player? player, SessionInterest interest, int budget, ref int start, out int records, Action<ObjectDeltaMeasure>? measured = null, List<int>? waiting = null, TrafficCounter? traffic = null)
    {
        const int Places = WorldLimits.Objects - 1;
        var begin = writer.Length;
        var count = 0;
        var own = player?.Object ?? 0;
        // ReviewV3 №186: список ожидания — переиспользуемый буфер вызывающего (не общий пул: правило 4b).
        waiting ??= []; waiting.Clear();
        if (own > 0)
        {
            switch (Write(ref writer, world, mirror, player, interest, own, begin, budget, count, measured, traffic))
            {
                case Outcome.Written:
                    count++;
                    break;
                case Outcome.WaitsForParent:
                    waiting.Add(own);
                    break;
                case Outcome.OverBudget:
                    records = count;
                    return false;
            }
        }

        start = Math.Clamp(start, 1, Places);
        for (var n = 0; n < Places; n++)
        {
            var index = 1 + ((start - 1 + n) % Places);
            if (index == own)
            {
                continue;
            }

            switch (Write(ref writer, world, mirror, player, interest, index, begin, budget, count, measured, traffic))
            {
                case Outcome.Written:
                    count++;
                    break;
                case Outcome.WaitsForParent:
                    waiting.Add(index);
                    break;
                case Outcome.OverBudget:
                    start = index;
                    records = count;
                    return false;
            }
        }

        // Children whose parents went later in this update.
        for (var progress = true; progress && waiting.Count > 0;)
        {
            progress = false;
            for (var i = 0; i < waiting.Count; i++)
            {
                switch (Write(ref writer, world, mirror, player, interest, waiting[i], begin, budget, count, measured, traffic))
                {
                    case Outcome.Written:
                        count++;
                        waiting.RemoveAt(i--);
                        progress = true;
                        break;
                    case Outcome.OverBudget:
                        records = count;
                        return false;
                }
            }
        }

        records = count;
        return waiting.Count == 0;
    }

    // One object's record against the mirror: a deletion for an object the client should not have,
    // nothing when nothing changed. A place the mirror forgot (a resync) goes either way.
    [WireFormat]
    private static Outcome Write(ref NetWriter writer, ServerWorld world, ObjectMirror mirror, Player? player, SessionInterest interest, int index, int begin, int budget, int records, Action<ObjectDeltaMeasure>? measured, TrafficCounter? traffic)
    {
        var mark = writer.Length;
        var obj = world[index];
        if (obj is null || obj.IsDestroyed || (obj.Core.Flags & ObjectFlags.NoUpdate) != 0 || !interest.Wants(index))
        {
            if (mirror.Generations[index] == 0 && !mirror.Unknown[index])
            {
                return Outcome.Same;
            }

            writer.WriteUInt16((ushort)index);
            if (OverBudget(ref writer, begin, budget, mark, records))
            {
                return Outcome.OverBudget;
            }

            measured?.Invoke(new(index, mirror.ClassNumbers[index], writer.Length - mark, true));
            if (traffic is not null) { traffic.Deletions += writer.Length - mark; }
            mirror.Known(index);
            mirror.Generations[index] = 0;
            mirror.Cores[index] = default;
            mirror.States[index] = null;
            mirror.ClassNumbers[index] = 0;
            return Outcome.Written;
        }

        var parent = obj.Core.Parent;
        if (parent != 0 && world[parent] is { } holder && (holder.Core.Flags & ObjectFlags.NoUpdate) == 0 && mirror.Generations[parent] != holder.Generation)
        {
            return Outcome.WaitsForParent;
        }

        // A forgotten place has generation 0 in the mirror, an object never has: it goes whole.
        var isNew = mirror.Generations[index] != obj.Generation;
        var headerAt = writer.Reserve(2);
        var header = index | ObjectRecord.Alive;
        if (isNew)
        {
            header |= ObjectRecord.New;
            writer.WriteUInt16(obj.Generation);
            writer.WriteUInt16((ushort)obj.ClassNumber);
        }

        var clientFlags = player?.FlagsOf(index) ?? ObjectFlags.None;
        var baseline = isNew ? default : mirror.Cores[index];
        var core = obj.Core.ForClient(clientFlags);
        if (ObjectCore.WriteDelta(ref writer, in core, in baseline))
        {
            header |= ObjectRecord.HasCore;
        }

        var coreEnd = writer.Length;
        var stateSize = obj.StateSize;
        if (stateSize > 0)
        {
            var lengthAt = writer.Reserve(2);
            var stateBaseline = isNew || mirror.States[index] is not { } known || known.Length != stateSize ? new byte[stateSize] : known;
            if (obj.WriteStateDelta(ref writer, stateBaseline, clientFlags))
            {
                // #101: a record has 16 bits for the state's length. A longer state is refused outright
                // (a class whose state cannot reach clients is broken): an error of the session's
                // protocol, which closes it, not an overflow out of the server's tick.
                var stateLength = writer.Length - lengthAt - 2;
                if (stateLength > ushort.MaxValue)
                {
                    writer.Truncate(mark);
                    throw new ProtocolException($"The state of {obj} takes {stateLength} bytes, a record carries {ushort.MaxValue} at most.");
                }

                writer.PatchUInt16(lengthAt, (ushort)stateLength);
                header |= ObjectRecord.HasState;
            }
            else
            {
                writer.Truncate(lengthAt);
            }
        }

        if (!isNew && (header & (ObjectRecord.HasCore | ObjectRecord.HasState)) == 0)
        {
            writer.Truncate(mark);
            return Outcome.Same;
        }

        writer.PatchUInt16(headerAt, (ushort)header);
        if (OverBudget(ref writer, begin, budget, mark, records))
        {
            return Outcome.OverBudget;
        }

        measured?.Invoke(new(index, obj.ClassNumber, writer.Length - mark, false));
        if (traffic is not null)
        {
            if (isNew) { traffic.Whole += writer.Length - mark; }
            else { traffic.Core += coreEnd - mark; traffic.State += writer.Length - coreEnd; }
        }

        mirror.Known(index);
        mirror.Generations[index] = obj.Generation;
        mirror.ClassNumbers[index] = obj.ClassNumber;
        mirror.Cores[index] = core;
        if (stateSize > 0)
        {
            var state = mirror.States[index] is { } buffer && buffer.Length == stateSize ? buffer : new byte[stateSize];
            obj.CopyState(state, clientFlags);
            mirror.States[index] = state;
        }
        else
        {
            mirror.States[index] = null;
        }

        return Outcome.Written;
    }

    // A record that does not fit is taken back, unless it is the first: one record always goes.
    private static bool OverBudget(ref NetWriter writer, int begin, int budget, int mark, int records)
    {
        if (writer.Length - begin <= budget || records == 0)
        {
            return false;
        }

        writer.Truncate(mark);
        return true;
    }
}
