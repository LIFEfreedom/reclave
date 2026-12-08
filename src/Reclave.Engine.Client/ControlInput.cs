using System.Numerics;
using System.Text;

namespace Reclave.Engine.Client;

/// <summary>
/// What the player does, as control records (the client's commands, GameWorld.dll 100E5970;
/// analysis/engine/client.md §Ввод → кадр управления): the move vector, the buttons and the turns
/// of the view the host's binds give, and commands. A change of the vector or of the buttons is a
/// record at once. Turns of the view are summed into look records on a fixed schedule of
/// <see cref="LookInterval"/>: the original sent one every frame, and since a character on the
/// ground steps its physics before every such record, its acceleration depended on the frame rate
/// (docs/decisions.md, «Выбрано пользователем»). The schedule keeps its phase, so any frame
/// rate from 60 up gives 60 records a second; a frame up to <see cref="LookSlack"/> early still
/// takes its turn, and after a pause in the turns the schedule starts again from that frame. When
/// nothing went for <see cref="KeepAlive"/>, the move vector goes again, so the server's frames go
/// on (100CBCE0). Paused, nothing is taken; a full queue takes nothing either, and what was not
/// taken goes with a later frame. When the queue's <see cref="ControlQueue.ShownTick"/> changed, the
/// frame's records start with a <see cref="ControlCommands.ShownTick"/> command: the remake's, so the
/// server can credit a block the player raised before the blow showed (docs/decisions.md,
/// «Выбрано пользователем» 20); it does not count as a record for the move vector's repeat.
/// </summary>
public sealed class ControlInput(ControlQueue queue)
{
    /// <summary>Seconds between look records: 60 a second.</summary>
    public const double LookInterval = 1.0 / 60;

    /// <summary>How early a frame may take a look record's turn: a quarter of the interval.</summary>
    public const double LookSlack = LookInterval / 4;

    /// <summary>Seconds without a record after which the move vector goes again.</summary>
    public const double KeepAlive = 0.025;

    private const double LookUnits = 65536;

    private readonly ControlClock _clock = new();
    private Vector3 _move;
    private Vector3 _sentMove;
    private ControlButtons _buttons;
    private ControlButtons _sentButtons;
    private double _pitch;
    private double _yaw;
    private double _nextLook = double.NegativeInfinity;
    private double _lastRecord = double.NegativeInfinity;
    private int _stampedTick = -1;
    private bool _paused;

    /// <summary>Turns of pitch per unit of mouse movement down (MOUSESPEEDY, 0.0005 by default, 100C4260).</summary>
    public float MouseSpeedY { get; set; } = 0.0005f;

    /// <summary>Turns of yaw per unit of mouse movement right (MOUSESPEEDX).</summary>
    public float MouseSpeedX { get; set; } = 0.0005f;

    /// <summary>TIMESCALE: the records' time runs by it (1 until the client's registry says otherwise).</summary>
    public float TimeScale { get; set; } = 1;

    /// <summary>The move vector: forward − backward, left − right, up − down, each in [−1, 1].</summary>
    public Vector3 Move => _move;

    public ControlButtons Buttons => _buttons;

    /// <summary>
    /// The game is paused: no records are taken (AddCmd); after it the time starts again from 0, so
    /// the first record does not claim the pause.
    /// </summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused && !value)
            {
                _clock.Reset();
            }

            _paused = value;
        }
    }

    public void SetMove(Vector3 move) => _move = Vector3.Clamp(move, -Vector3.One, Vector3.One);

    public void Press(ControlButtons buttons) => _buttons |= buttons;

    public void Release(ControlButtons buttons) => _buttons &= ~buttons;

    /// <summary>Releases every button (releaseall: menus, focus lost).</summary>
    public void ReleaseAll() => _buttons = ControlButtons.None;

    /// <summary>A mouse movement (look dx,dy): right turns the yaw, down the pitch.</summary>
    public void Look(float dx, float dy)
    {
        if (_paused)
        {
            return;
        }

        _pitch -= dy * MouseSpeedY * LookUnits;
        _yaw += dx * MouseSpeedX * LookUnits;
    }

    /// <summary>Ms from the last record to <paramref name="now"/> as a record would count them: how far past its records the prediction goes.</summary>
    public int PendingMilliseconds(double now) => _paused ? 0 : _clock.Peek(now, TimeScale);

    /// <summary>A command record now (cmd, impulse); false when the queue is full.</summary>
    public bool Command(double now, byte command, ReadOnlySpan<byte> parameters = default) => Add(now, ControlRecord.Command(command, parameters));

    /// <summary>cmd_forced: запись при паузе; права по-прежнему проверяет сервер.</summary>
    public bool CommandForced(double now, byte command) => Add(now, ControlRecord.Command(command), forced: true);

    /// <summary>Activates a named or numeric RPG item (the original's <c>activateitem</c> record 7).</summary>
    public bool ActivateItem(double now, string item)
    {
        var size = Encoding.UTF8.GetByteCount(item);
        if (size > ControlRecord.MaxData)
        {
            return false;
        }

        Span<byte> data = stackalloc byte[size];
        Encoding.UTF8.GetBytes(item, data);
        return Add(now, new ControlRecord(ControlType.ActivateItem, data));
    }

    /// <summary>
    /// The host dropped time (a gap of more than a second runs one tick, Р10): the next record starts
    /// from 0 again, so it does not claim time the server never ran.
    /// </summary>
    public void RestartClock() => _clock.Reset();

    /// <summary>
    /// The records the frame's input makes, at <paramref name="now"/> seconds of the host's clock:
    /// the tick shown when it changed, buttons and move vector when they changed, the summed turn when
    /// its turn came, the move vector again when nothing went for a while.
    /// </summary>
    public void Update(double now)
    {
        if (_paused)
        {
            return;
        }

        if (queue.ShownTick is var shown and >= 0 && shown != _stampedTick && Add(now, ShownTickRecord(shown), keepsAlive: false))
        {
            _stampedTick = shown;
        }

        if (_buttons != _sentButtons && Add(now, ControlRecord.Buttons(_buttons)))
        {
            _sentButtons = _buttons;
        }

        if (_move != _sentMove && Add(now, ControlRecord.Move(_move)))
        {
            _sentMove = _move;
        }

        if ((_pitch != 0 || _yaw != 0) && now >= _nextLook - LookSlack)
        {
            var pitch = (short)Math.Clamp(Math.Round(_pitch), short.MinValue, short.MaxValue);
            var yaw = (short)Math.Clamp(Math.Round(_yaw), short.MinValue, short.MaxValue);
            if ((pitch != 0 || yaw != 0) && Add(now, ControlRecord.Look(0, pitch, yaw)))
            {
                _pitch -= pitch;
                _yaw -= yaw;
                _nextLook = now - _nextLook >= LookInterval ? now + LookInterval : _nextLook + LookInterval;
            }
        }

        if (now - _lastRecord > KeepAlive)
        {
            Add(now, ControlRecord.Move(_move));
        }
    }

    /// <summary>A new world: nothing pending, buttons up, the clock from 0.</summary>
    public void Reset()
    {
        _move = Vector3.Zero;
        _sentMove = Vector3.Zero;
        _buttons = ControlButtons.None;
        _sentButtons = ControlButtons.None;
        _pitch = 0;
        _yaw = 0;
        _nextLook = double.NegativeInfinity;
        _lastRecord = double.NegativeInfinity;
        _stampedTick = -1;
        _clock.Reset();
    }

    // The tick shown, its low 24 bits: at 20 ticks a second they wrap after nine days.
    private static ControlRecord ShownTickRecord(int tick) =>
        ControlRecord.Command(ControlCommands.ShownTick, [(byte)tick, (byte)(tick >> 8), (byte)(tick >> 16)]);

    // A record now, its time from the last one; a full queue takes nothing and leaves the clock, so
    // the time goes with the next record that fits. A record that does not keep the server's frames
    // going leaves the move vector's repeat as it was.
    private bool Add(double now, ControlRecord record, bool forced = false, bool keepsAlive = true)
    {
        if (_paused && !forced || queue.Count >= ControlQueue.Capacity)
        {
            return false;
        }

        record.Time = _clock.Next(now, TimeScale);
        if (!queue.Add(record, out _))
        {
            return false;
        }

        if (keepsAlive)
        {
            _lastRecord = now;
        }

        return true;
    }
}
