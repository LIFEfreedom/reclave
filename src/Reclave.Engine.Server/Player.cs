namespace Reclave.Engine.Server;

/// <summary>
/// A player slot (CPlayer, analysis/engine/server.md §Команды игрока): a client's or a bot's, the
/// object it plays (+856) and the queue of control records its client sends. Each tick the world
/// cuts frames of 0.05 s from the queue and refreshes the object once per frame; during that
/// refresh the object reads <see cref="Frame"/>. The server does not trust the time a client
/// declares: its records together get at most the time the server's clock has given, plus
/// <see cref="Tolerance"/> — the rest of a record's time is dropped (docs/architecture.md §Сервер,
/// «Ввод от клиентов»); the original believed it and refreshed the object up to five times a tick.
/// Time the client has not declared yet stays its own for <see cref="MaxLag"/>: records a stalled
/// link holds back come all at once and keep their time, so the server cuts them into the frames the
/// client's prediction cut.
/// </summary>
public sealed class Player
{
    /// <summary>Ms a client may declare ahead of the server's clock.</summary>
    public const int Tolerance = 250;

    /// <summary>Ms a client's records may come behind the server's clock and still get their time.</summary>
    public const int MaxLag = 1000;

    /// <summary>Frames one tick takes from a queue at most: the tolerance and the tick's own.</summary>
    public const int MaxFramesPerTick = (Tolerance / ControlQueue.FrameMs) + 1;

    /// <summary>
    /// Ticks a frame held back may stay unneeded before it is taken (10 s): a calm line gets its
    /// latency back, at the price of one tick of two frames.
    /// </summary>
    public const int ReleaseTicks = 200;

    private int _calm;

    private readonly Dictionary<int, ObjectFlags> _objectFlags = [];
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);

    internal Player(int slot, int client)
    {
        Slot = slot;
        Client = client;
    }

    /// <summary>The client's registry the server writes for it (windows, HUD, PLAYEROBJ, GAMEOBJ).</summary>
    public ClientRegistry Registry { get; } = new();

    /// <summary>The client's variables (NAME, MODEL, TEAM, RATE…) as it last sent them.</summary>
    public IReadOnlyDictionary<string, string> Variables => _variables;

    /// <summary>The flags an object has for this client only (the record «object × client»).</summary>
    public ObjectFlags FlagsOf(int index) => _objectFlags.GetValueOrDefault(index);

    /// <summary>
    /// Sets an object's flags for this client (0x20 — its own character, 0x100 — its velocity, 0x200
    /// — its turn): the game object marks the character it gives the player so.
    /// </summary>
    public void SetFlagsOf(int index, ObjectFlags flags)
    {
        if (flags == ObjectFlags.None)
        {
            _objectFlags.Remove(index);
        }
        else
        {
            _objectFlags[index] = flags;
        }
    }

    /// <summary>The slot's number, PLAYERNR of its object.</summary>
    public int Slot { get; }

    /// <summary>The client whose slot it is, −1 for a bot.</summary>
    public int Client { get; }

    /// <summary>The object the slot plays, 0 for none.</summary>
    public int Object { get; internal set; }

    /// <summary>Control records received and not taken yet.</summary>
    public ControlQueue Queue { get; } = new();

    /// <summary>The frame the object's refresh is for, null outside the players' pass.</summary>
    public ControlFrame? Frame { get; internal set; }

    /// <summary>
    /// Whether the object's refresh this tick moves it (CPlayer+288): false when no records came —
    /// the object is refreshed with the others, without physics.
    /// </summary>
    public bool Moves { get; internal set; }

    /// <summary>The number of the last record taken into a frame, <see cref="ControlQueue.NoNumber"/> before one.</summary>
    public int LastControl { get; internal set; } = ControlQueue.NoNumber;

    /// <summary>The number of the last record received, <see cref="ControlQueue.NoNumber"/> before one: one that does not follow it is a repeat.</summary>
    public int LastReceived { get; internal set; } = ControlQueue.NoNumber;

    /// <summary>
    /// Whether the player may cheat (noclip, giveall, summon…): the host decides for its own client
    /// and, separately, for the others (docs/architecture.md §Сервер, «Ввод от клиентов»); a bot's
    /// slot may not unless told.
    /// </summary>
    public bool Cheats { get; set; }

    /// <summary>Ms the client may still declare.</summary>
    public int Credit { get; private set; } = Tolerance;

    /// <summary>Records dropped because the queue was full.</summary>
    public int Dropped { get; private set; }

    /// <summary>Records whose time the credit cut, and the ms cut off them (step 10's measurements).</summary>
    public int CutRecords { get; private set; }

    public long CutMilliseconds { get; private set; }

    /// <summary>The most time the client had left undeclared: ms of credit past the tolerance.</summary>
    public int MostBehind { get; private set; }

    /// <summary>Ticks by the frames of its records the player's object took in them: 0, 1, 2, 3 or more.</summary>
    public int[] FramesPerTick { get; } = new int[4];

    /// <summary>
    /// Whether a tick that finds two frames or more keeps one back for the next (archive #21,
    /// docs/decisions.md, «Выбрано пользователем» 27): records a bad line brings in bunches move the
    /// object a frame a tick, not 0 and 2, for everyone who sees it; false — the original's rule, every
    /// frame there is.
    /// </summary>
    public bool HoldsBack { get; set; } = true;

    /// <summary>Ticks that kept a frame back: each made the player's input 0.05 s later on the server.</summary>
    public int HeldTicks { get; private set; }

    /// <summary>Frames held back that went unneeded for <see cref="ReleaseTicks"/> and were taken.</summary>
    public int Releases { get; private set; }

    /// <summary>
    /// How many of the <paramref name="ready"/> frames a tick takes: all of them by the original's rule;
    /// with <see cref="HoldsBack"/> one fewer when there are two or more — the frame kept back
    /// covers the next tick if the line brings nothing in it. A frame that stayed unneeded for
    /// <see cref="ReleaseTicks"/> goes with the others.
    /// </summary>
    internal int FramesToTake(int ready)
    {
        if (!HoldsBack || ready < 2)
        {
            _calm = 0;
            return ready;
        }

        if (++_calm > ReleaseTicks)
        {
            _calm = 0;
            Releases++;
            return ready;
        }

        HeldTicks++;
        return ready - 1;
    }

    /// <summary>
    /// A record from the client: its time cut to the credit, queued. A full queue drops it and
    /// keeps its time (the original's "Client cmd buffer full. Zonking it..." emptied the queue).
    /// </summary>
    public void Receive(ControlRecord record)
    {
        var time = Math.Min(record.Time, Credit);
        if (record.Time > Credit)
        {
            CutRecords++;
            CutMilliseconds += record.Time - Credit;
        }

        record.Time = (byte)time;
        if (Queue.Append(record))
        {
            Credit -= time;
        }
        else
        {
            Dropped++;
        }
    }

    public override string ToString() => $"player {Slot} (client {Client}, object {Object})";

    // A tick passed: its time is credit, up to the tolerance and the lag.
    internal void Tick()
    {
        Credit = Math.Min(Credit + ControlQueue.FrameMs, Tolerance + MaxLag);
        MostBehind = Math.Max(MostBehind, Credit - Tolerance);
    }

    // The frames a tick gave the object.
    internal void CountFrames(int frames) => FramesPerTick[Math.Min(frames, FramesPerTick.Length - 1)]++;

    internal void SetVariables(IEnumerable<KeyValuePair<string, string>> variables)
    {
        foreach (var (key, value) in variables)
        {
            _variables[key] = value;
        }
    }

    // The object left the world: its place may hold another.
    internal void Forget(int index) => _objectFlags.Remove(index);

    // A new world: the records of the old one mean nothing, its objects are gone.
    internal void Reset()
    {
        Object = 0;
        Frame = null;
        Moves = false;
        Queue.Clear();
        LastControl = ControlQueue.NoNumber;
        LastReceived = ControlQueue.NoNumber;
        Credit = Tolerance;
        _calm = 0;
        _objectFlags.Clear();
        Registry.Set(ClientRegistry.Main, ClientRegistry.PlayerObject, 0);
        Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraTarget, 0);
        Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration, 0);
    }

    // The client entered the game: what it sent before is not the game's — the queue starts empty,
    // nothing is confirmed, the credit is the tolerance (the client's clock starts from 0 too).
    internal void EnterGame()
    {
        Frame = null;
        Moves = false;
        Queue.Clear();
        LastControl = ControlQueue.NoNumber;
        LastReceived = ControlQueue.NoNumber;
        Credit = Tolerance;
        _calm = 0;
    }
}
