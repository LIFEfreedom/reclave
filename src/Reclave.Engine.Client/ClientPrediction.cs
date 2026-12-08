using System.Numerics;

namespace Reclave.Engine.Client;

/// <summary>Одна сверка подтверждённого кадра; события не объединяются при получении нескольких обновлений за кадр.</summary>
public readonly record struct PredictionCheck(int Tick, float Distance, Vector3 Position, int ImpactAge);

/// <summary>
/// What a class keeps for the prediction of its object besides the core and the class state: the
/// part the server does not send — a character's move vector and angles, its animation, the
/// camera's springs (the client data the original copied with every copy, GameClasses.dll 1013FB90).
/// </summary>
public interface IPredictionData
{
    /// <summary>Becomes a copy of <paramref name="other"/>, made by the same class.</summary>
    void CopyFrom(IPredictionData other);
}

/// <summary>
/// The client's prediction of the object it plays (docs/architecture.md §Клиент, <c>Prediction</c>;
/// the static 5 of the player's class, GameClasses.dll 10161A10; analysis/gameplay/physics.md §Три
/// режима предсказания). A copy — core, class state and the class's own data — is brought every
/// frame from the server's state over the records the server has not confirmed yet, in frames of
/// 0.05 s cut as the server cuts them, at most <see cref="MaxFrames"/>, and then a tail up to now;
/// the frame draws the object and places the camera by this head. A frame is known by the last
/// record taken by its end and the remainder after it — an update names the server's so, and frames
/// without records after a record (one record longer than a frame) differ by the remainder alone.
/// Before an update is applied the class's data is brought up to the frame the update confirms
/// (mode 1); after it the copy predicted for that frame is compared with the server's (mode 2): a
/// miss is counted and, with <see cref="ShowMisses"/>, logged. The next frame starts from the new
/// state; a separate visual offset softens small corrections without moving this copy or physics.
/// While the copy steps the client's physics sees it under the object's
/// index, and the copies the server moves on their own paths stand where it will have them for each
/// frame (the plan's gamephysics platforms, <see cref="ClientClass.PlaceForPrediction"/>) — those
/// within <see cref="Reach"/> of the object; the rest stand where the server has them. Unlike the
/// original no chain of copies is kept from frame to frame: every frame steps them all again, so
/// what a class does once (a sound) it keys by what its frames are, not by the tick they fall on.
/// The tail moves the copy only; what a class does once a tick waits for a whole frame.
/// </summary>
public sealed class ClientPrediction
{
    /// <summary>Whole frames a prediction steps at most (the original's 20 copies).</summary>
    public const int MaxFrames = 20;

    /// <summary>A predicted place further than this from the server's is a miss (10161A10: "Prediction miss by %f units").</summary>
    public const float MissTolerance = 0.001f;

    /// <summary>Смещение картинки линейно гаснет за 0,1 с; у симуляции нет этого смещения.</summary>
    public const double SmoothingSeconds = 0.1;

    /// <summary>Замеры 148 миров: обычные промахи до 14, разрывы — от 1 075. За пределом 32 прыгаем сразу.</summary>
    public const float SmoothingThreshold = 32;

    /// <summary>
    /// How near the object's box a copy the prediction would move must be to be moved: what a running
    /// character and a platform cover in the frames predicted, with room to spare.
    /// </summary>
    public const float Reach = 1024;

    private const int Place = 128;

    private readonly ClientWorld _world;
    private readonly ControlFrame _frame = new();
    private readonly Dictionary<(int Number, int Remainder), Vector3> _predicted = [];
    private readonly List<(int Number, int Remainder)> _stale = [];
    private readonly List<(ClientObject Copy, ObjectCore Core)> _arranged = [];
    private ObjectCore _core;
    private byte[] _state = [];
    private IPredictionData? _head;
    private IPredictionData? _confirmed;
    private ClientObject? _object;
    private int _confirmedNumber = ControlQueue.NoNumber;
    private int _confirmedRemainder;
    private ulong _placementRevision;
    private Vector3 _pendingCorrection;
    private bool _correctionBlocked;
    private Vector3 _visualStart;
    private double _visualStarted;
    private double _visualTime;

    internal ClientPrediction(ClientWorld world) => _world = world;

    /// <summary>The client predicts (the user registry's NOPREDICT turns it off).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Misses go to the log (SHOWMISS).</summary>
    public bool ShowMisses { get; set; }

    /// <summary>Сглаживать малые поправки рисунка модели и камеры, не изменяя симуляцию.</summary>
    public bool SmoothingEnabled { get; set; } = true;

    /// <summary>Только смещение рисунка своей модели и начала трасс камеры; WorldMatrix остаётся физической головой.</summary>
    public Vector3 VisualOffset { get; private set; }

    /// <summary>The index of the object predicted, 0 for none.</summary>
    public int Index => _object?.Index ?? 0;

    /// <summary>The copy steps now: the client's physics sees it under <see cref="Index"/>.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>The last <see cref="Predict"/> made a head since the last update: the frame shows the object by it.</summary>
    public bool HasHead { get; private set; }

    /// <summary>The copy's core; after <see cref="Predict"/>, the head's.</summary>
    public ref ObjectCore Core => ref _core;

    /// <summary>The copy's class state.</summary>
    public Span<byte> State => _state;

    /// <summary>The class's data of the copy.</summary>
    public IPredictionData? Data => _head;

    /// <summary>Where the head stands (its world matrix after the last frame).</summary>
    public Matrix4x4 WorldMatrix { get; private set; } = Matrix4x4.Identity;

    /// <summary>How far into a tick past its last whole frame the head is: the tail's end, 0…1.</summary>
    public float Fraction { get; private set; }

    /// <summary>The server tick the frame being stepped will be taken on (the confirmed tick plus the frames before it).</summary>
    public int FrameTick { get; private set; }

    /// <summary>The frame being stepped is a whole one; false for the tail.</summary>
    public bool WholeFrame { get; private set; }

    /// <summary>Frames the last prediction stepped, the tail included.</summary>
    public int Frames { get; private set; }

    /// <summary>Records whose predicted place an update confirmed and compared (mode 2).</summary>
    public int Checks { get; private set; }

    /// <summary>Of those, places further than <see cref="MissTolerance"/> from the server's.</summary>
    public int Misses { get; private set; }

    /// <summary>Copies the last prediction stood where the server will have them (platforms within <see cref="Reach"/>).</summary>
    public int Arranged { get; private set; }

    /// <summary>The last miss, units.</summary>
    public float LastMiss { get; private set; }

    /// <summary>Where the server had the object at the last miss.</summary>
    public Vector3 LastMissAt { get; private set; }

    /// <summary>Диагностика каждой сверки; вызывается после обновления обычных счётчиков.</summary>
    public Action<PredictionCheck>? Checked { get; set; }

    /// <summary>Whether <paramref name="index"/> is the copy stepping now.</summary>
    public bool Predicts(int index) => IsRunning && _object is { } obj && obj.Index == index;

    /// <summary>
    /// Mode 0, once a frame (10161A10 from the camera): the head from the server's state over the
    /// unconfirmed records and <paramref name="tailMs"/> past the last of them (the original's
    /// pseudo-record). Nothing when the client plays no object its class predicts, or the prediction
    /// is off: the frame then shows the server's state.
    /// </summary>
    public void Predict(int tailMs, double? now = null)
    {
        HasHead = false;
        Frames = 0;
        if (Target() is not { } obj)
        {
            return;
        }

        UpdateVisualOffset(now ?? _world.Time);

        Begin(obj);
        var queue = _world.Controls;
        var start = 0;
        var remainder = queue.Remainder;
        var pending = queue.Milliseconds;
        var tick = _world.ServerTick;
        var whole = 0;
        var last = queue.Acknowledged;
        while (whole < MaxFrames && pending + remainder > ControlQueue.FrameMs)
        {
            var taken = queue.Slice(start, remainder, _frame, out var next);
            ++tick;
            Step(obj, tick, Place, true);
            if (_frame.Count > 0)
            {
                last = _frame.LastNumber;
            }

            if (last != ControlQueue.NoNumber)
            {
                _predicted[(last, next)] = _world.Physics.WorldMatrix(obj.Index).Translation;
            }

            for (var i = 0; i < taken; i++)
            {
                pending -= queue[start + i].Time;
            }

            start += taken;
            remainder = next;
            whole++;
        }

        // The tail: the records left fit into the next frame; it ends where a record made now would be.
        var end = remainder + pending + tailMs;
        Fraction = 0;
        if (whole < MaxFrames && end > 0)
        {
            queue.Slice(start, remainder, _frame, out _);
            var place = Math.Min(Place, end * Place / ControlQueue.FrameMs);
            Step(obj, tick + 1, place, false);
            Fraction = place / (float)Place;
        }

        End(obj);
        HasHead = true;
    }

    /// <summary>Forgets the object and its data: a new world, another object.</summary>
    public void Clear()
    {
        _object = null;
        _head = null;
        _confirmed = null;
        _confirmedNumber = ControlQueue.NoNumber;
        _confirmedRemainder = 0;
        _predicted.Clear();
        ResetVisualOffset();
        HasHead = false;
        IsRunning = false;
    }

    /// <summary>
    /// Mode 1, before an update confirming the frame that ends after record <paramref name="confirmed"/>
    /// with <paramref name="remainder"/> left is applied: a copy of the server's state so far steps the
    /// frames the server took up to that one — frames without records after the record too — so the
    /// class's data becomes what the server's is at that frame; the update then brings the rest. A
    /// frame the queue cannot reach leaves the data as it was ("FRAME NOT FOUND").
    /// </summary>
    internal void BeforeUpdate(int confirmed, int remainder)
    {
        HasHead = false;
        if (_object is not { } obj || _world[obj.Index] != obj || _confirmed is null || confirmed == ControlQueue.NoNumber
            || (confirmed == _confirmedNumber && remainder == _confirmedRemainder))
        {
            return;
        }

        _confirmedNumber = confirmed;
        _confirmedRemainder = remainder;
        var queue = _world.Controls;
        Begin(obj);
        var start = 0;
        var left = queue.Remainder;
        var last = queue.Acknowledged;
        var tick = _world.ServerTick;
        var found = false;
        for (var n = 0; !found && n < MaxFrames + (ControlRecord.MaxTime / ControlQueue.FrameMs); n++)
        {
            var taken = queue.Slice(start, left, _frame, out var next);
            Step(obj, ++tick, Place, true);
            if (_frame.Count > 0)
            {
                last = _frame.LastNumber;
            }

            start += taken;
            left = next;
            found = last == confirmed && left == remainder;
        }

        Restore();
        IsRunning = false;
        if (found)
        {
            _confirmed.CopyFrom(_head!);
        }
    }

    /// <summary>
    /// Mode 2, after the update: the place predicted for the confirmed frame against the server's.
    /// Places of frames the server has passed are forgotten.
    /// </summary>
    internal void AfterUpdate(int confirmed, int remainder)
    {
        if (_object is not { } obj)
        {
            return;
        }

        if (_world[obj.Index] != obj)
        {
            Clear();
            return;
        }

        var revision = obj.Class.PredictionPlacementRevision(obj);
        var continuous = _placementRevision == revision;
        if (!continuous)
        { ResetVisualOffset(); _placementRevision = revision; }

        if (_predicted.Remove((confirmed, remainder), out var place))
        {
            Checks++;
            var miss = Vector3.Distance(place, obj.CoreMatrix.Translation);
            var impactTick = obj.Class.PredictionImpactTick(obj);
            var impactAge = impactTick >= 0 && impactTick <= _world.ServerTick ? _world.ServerTick - impactTick : -1;
            // До следующего Predict все сверки сравниваются с одной старой цепочкой.
            // Последняя ошибка заменяет предыдущую, а граница блокирует всё окно.
            if (!SmoothingEnabled || !continuous || miss > SmoothingThreshold) { ResetVisualOffset(); }
            else if (!_correctionBlocked) { _pendingCorrection = place - obj.CoreMatrix.Translation; }
            if (miss > MissTolerance)
            {
                Misses++;
                LastMiss = miss;
                LastMissAt = obj.CoreMatrix.Translation;
                if (ShowMisses)
                {
                    _world.Log?.Invoke(FormattableString.Invariant($"Prediction miss by {miss} units at tick {_world.ServerTick}, record {confirmed} and {remainder} ms: predicted {place}, the server has {obj.CoreMatrix.Translation}"));
                }
            }
            Checked?.Invoke(new(_world.ServerTick, miss, obj.CoreMatrix.Translation, impactAge));
        }

        // What stays: frames of records the queue still holds, and frames without records after the
        // confirmed one that the server has not passed yet (the remainder goes down a frame at a time).
        var queue = _world.Controls;
        _stale.Clear();
        foreach (var key in _predicted.Keys)
        {
            if (key.Number == confirmed ? key.Remainder >= remainder : !Holds(queue, key.Number))
            {
                _stale.Add(key);
            }
        }

        foreach (var key in _stale)
        {
            _predicted.Remove(key);
        }
    }

    private static bool Holds(ControlQueue queue, int number)
    {
        for (var i = 0; i < queue.Count; i++)
        {
            if (queue[i].Number == number)
            {
                return true;
            }
        }

        return false;
    }

    // The object to predict: the client's own, of a class that predicts it now; a new one starts
    // with fresh data.
    private ClientObject? Target()
    {
        if (!Enabled || _world[_world.PlayerObject] is not { WaitsForParent: false } obj || !obj.Class.Predicts(obj, _world))
        {
            Clear();
            return null;
        }

        if (_object != obj)
        {
            Clear();
            _object = obj;
            _placementRevision = obj.Class.PredictionPlacementRevision(obj);
            _confirmed = obj.Class.CreatePredictionData(obj, _world);
            _head = obj.Class.CreatePredictionData(obj, _world);
            _state = new byte[obj.State.Length];
        }

        return _confirmed is null || _head is null ? null : obj;
    }

    // The copy from the server's state and the confirmed data, in the physics under its index; the
    // copies the prediction may move — those within reach of the object — are noted as the server
    // sent them.
    private void Begin(ClientObject obj)
    {
        _core = obj.Core;
        obj.State.CopyTo(_state.AsSpan());
        _head!.CopyFrom(_confirmed!);
        IsRunning = true;
        _world.Physics.Relink(obj.Index);
        _arranged.Clear();
        var near = _world.Physics.Bounds(obj.Index).Grow(Reach);
        foreach (var copy in _world.Objects)
        {
            if (copy != obj && !copy.WaitsForParent && copy.Class.ArrangesForPrediction(copy) && _world.Physics.Bounds(copy.Index).Overlaps(near))
            {
                _arranged.Add((copy, copy.Core));
            }
        }

        Arranged = _arranged.Count;
    }

    private void Step(ClientObject obj, int tick, int end, bool whole)
    {
        FrameTick = tick;
        WholeFrame = whole;
        foreach (var (copy, _) in _arranged)
        {
            if (copy.Class.PlaceForPrediction(copy, _world, tick, out var local, out var motion))
            {
                _world.Physics.Arrange(copy.Index, local, motion);
            }
        }

        obj.Class.PredictFrame(obj, _world, _frame, end);
        Frames++;
    }

    private void End(ClientObject obj)
    {
        WorldMatrix = _world.Physics.WorldMatrix(obj.Index);
        Restore();
        IsRunning = false;
    }

    // The moved copies back where the server has them.
    private void Restore()
    {
        foreach (var (copy, core) in _arranged)
        {
            copy.Core = core;
            _world.Physics.Relink(copy.Index);
        }

        _arranged.Clear();
    }

    private void UpdateVisualOffset(double now)
    {
        if (!SmoothingEnabled || now < _visualTime) { ResetVisualOffset(); }
        VisualOffset = _visualStart * (float)Math.Clamp(1 - (now - _visualStarted) / SmoothingSeconds, 0, 1);
        if (_pendingCorrection != Vector3.Zero)
        {
            VisualOffset += _pendingCorrection;
            if (VisualOffset.LengthSquared() > SmoothingThreshold * SmoothingThreshold) { VisualOffset = Vector3.Zero; }
            _visualStart = VisualOffset;
            _visualStarted = now;
            _pendingCorrection = Vector3.Zero;
        }
        _visualTime = now;
        _correctionBlocked = false;
    }

    private void ResetVisualOffset()
    { _pendingCorrection = _visualStart = VisualOffset = Vector3.Zero; _correctionBlocked = true; }
}
