using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Animations;

namespace Reclave.Game.Characters;

/// <summary>A character's sequences by animation number (101379D0).</summary>
public interface IAnimationSource
{
    /// <summary>The sequence of an animation number, or null: none, an empty cell, a sequence without keys.</summary>
    AnimationSequence? Find(int animation);
}

/// <summary>
/// Animation numbers both sides know (the game object's 0x132 and 0x133, GameClasses.dll 10058C10;
/// analysis/gameplay/character.md §Списки и номера): below 256 a cell of the character's list, above
/// it sequence N of a file — N | (k + 1) &lt;&lt; 8, where the original's k was a slot of a table of 64
/// files the game object kept and the remake's is the file's rank among the world's ANM: resources,
/// which the client has in the same order.
/// </summary>
public static class AnimationReferences
{
    /// <summary>The prefix of an animation file's resource.</summary>
    public const string Prefix = "ANM:";

    /// <summary>The number of sequence <paramref name="sequence"/> of <paramref name="file"/>, the file registered as a resource.</summary>
    public static int Global(MapResources resources, string file, int sequence)
    {
        var number = resources.GetOrAdd(Prefix + file.Trim());
        var rank = 0;
        for (var i = 1; i < number; i++)
        {
            if (resources.ClassOf(i) == ResourceClass.Animation)
            {
                rank++;
            }
        }

        return (sequence & 0xFF) | ((rank + 1) << 8);
    }

    /// <summary>The file and the sequence of a number above 255, or null.</summary>
    public static (string File, int Sequence)? Resolve(MapResources resources, int number)
    {
        var rank = (number >> 8) - 1;
        if (rank < 0)
        {
            return null;
        }

        for (var i = 1; i < resources.Count; i++)
        {
            if (resources.ClassOf(i) == ResourceClass.Animation && rank-- == 0)
            {
                return (ResourceNames.Rest(resources.NameOf(i)), number & 0xFF);
            }
        }

        return null;
    }

    /// <summary>
    /// A key's reference as a number: <c>animlist:N</c> the list's cell N, <c>File:N</c> a global
    /// number, a bare number itself; −1 for none.
    /// </summary>
    public static int Parse(MapResources resources, string? value)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0)
        {
            return -1;
        }

        var colon = text.LastIndexOf(':');
        if (colon < 0)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bare) ? bare : -1;
        }

        if (!int.TryParse(text.AsSpan(colon + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 0)
        {
            return -1;
        }

        var file = text[..colon].Trim();
        return file.Equals("animlist", StringComparison.OrdinalIgnoreCase) ? number : Global(resources, file, number);
    }
}

/// <summary>The sequences of one character: its ANIMLIST and the world's global references.</summary>
public sealed class CharacterAnimationSource(ResourceManager? files, MapResources resources, string list) : IAnimationSource
{
    private readonly Dictionary<int, AnimationSequence?> _found = [];
    private AnimationList? _list;
    private bool _listRead;

    /// <summary>ANIMLIST: the list's name.</summary>
    public string ListName { get; } = list;

    public AnimationSequence? Find(int animation)
    {
        if (animation < 0 || animation > 0xFFFF)
        {
            return null;
        }

        if (!_found.TryGetValue(animation, out var sequence))
        {
            sequence = Look(animation);
            _found[animation] = sequence;
        }

        return sequence;
    }

    private AnimationSequence? Look(int animation)
    {
        if (files is null)
        {
            return null;
        }

        string file;
        int number;
        if ((animation & 0xFF00) != 0)
        {
            if (AnimationReferences.Resolve(resources, animation) is not { } global)
            {
                return null;
            }

            (file, number) = global;
        }
        else
        {
            if (!_listRead)
            {
                _list = ListName.Length > 0 ? files.GetAnimationList(ListName) : null;
                _listRead = true;
            }

            if (_list?.Find(animation) is not { } entry)
            {
                return null;
            }

            (file, number) = (entry.File, entry.Sequence);
        }

        return files.GetAnimationSet(file) is { } set && number < set.Sequences.Count && set.Sequences[number].Keys.Count > 0 ? set.Sequences[number] : null;
    }
}

/// <summary>One record of a blending channel (16 bytes): time in ticks, the animation, the weight, the node from which it plays and its flags.</summary>
public record struct AnimationRecord(float Time, int Animation, float Weight, int Node, int Flags)
{
    /// <summary>No animation (0xFFFF).</summary>
    public const int None = 0xFFFF;

    public static AnimationRecord Empty => new(0, None, 0, 0, 0);
}

/// <summary>
/// One of a character's three blending channels (68 bytes at cd+1392, +1460, +1528): three records,
/// 0 the newest, and one waiting for the oldest to fade (1013F550). Flags of a record are the layer's
/// (<see cref="AnimationLayerFlags"/>) and two of time: 0x20 runs it back at half speed, 0x40 stops
/// it.
/// </summary>
public sealed class AnimationChannel
{
    private const float Step = 0.35f;

    private readonly AnimationRecord[] _records = [AnimationRecord.Empty, AnimationRecord.Empty, AnimationRecord.Empty];
    private AnimationRecord _waiting = AnimationRecord.Empty;
    private bool _hasWaiting;

    public ReadOnlySpan<AnimationRecord> Records => _records;

    internal void WriteSimulationState(BinaryWriter writer)
    {
        foreach (var record in _records) { Write(record); }
        writer.Write(_hasWaiting); Write(_waiting);
        void Write(AnimationRecord record)
        { writer.Write(record.Time); writer.Write(record.Animation); writer.Write(record.Weight); writer.Write(record.Node); writer.Write(record.Flags); }
    }

    /// <summary>
    /// A tick's request (1013F550): the newest record gains 0.35 of weight a tick, the one before
    /// loses as much once the newest is full (or empty), the oldest always; each advances a tick.
    /// The same animation from the same node within 4 ticks of its time goes on; another starts as
    /// the newest at weight 0 when the oldest has faded, and waits otherwise. A request that starts
    /// at once drops the waiting one — the original kept it and shifted it in later over the newer
    /// record, a copy that hurried the fade of the one before (Р15).
    /// </summary>
    public void Request(int animation, float time, int node, int flags)
    {
        if ((_waiting.Flags & 0x20) != 0)
        {
            _waiting.Time -= 0.5f;
        }
        else if ((flags & 0x40) == 0)
        {
            _waiting.Time += 1;
        }

        ref var newest = ref _records[0];
        newest.Weight = MathF.Min(newest.Weight + Step, 1);
        if (newest.Animation == AnimationRecord.None || newest.Weight > 0.99900001f)
        {
            _records[1].Weight = MathF.Max(_records[1].Weight - Step, 0);
        }

        _records[2].Weight = MathF.Max(_records[2].Weight - Step, 0);
        for (var i = 0; i < 3; i++)
        {
            if (i > 0)
            {
                ref var record = ref _records[i];
                if ((record.Flags & 0x20) != 0)
                {
                    record.Time -= 0.5f;
                }
                else if ((flags & 0x40) == 0)
                {
                    record.Time += 1;
                }

                continue;
            }

            if ((animation == _records[0].Animation && MathF.Abs(time - _records[0].Time) <= 4 && node == _records[0].Node) || (flags & 0x20) != 0)
            {
                _records[0].Flags = flags;
                if ((flags & 0x20) != 0)
                {
                    _records[0].Time -= 0.5f;
                }
                else if ((flags & 0x40) == 0)
                {
                    _records[0].Time += 1;
                }
            }
            else if (_records[2].Weight <= 0)
            {
                Shift(new AnimationRecord(time, animation, 0, node, flags));
                _hasWaiting = false;
            }
            else
            {
                _hasWaiting = true;
                _waiting = new AnimationRecord(time, animation, 0, node, flags);
            }
        }

        if (_records[2].Weight == 0 && _hasWaiting)
        {
            Shift(_waiting);
            _hasWaiting = false;
        }
    }

    /// <summary>Becomes a copy of <paramref name="other"/> (a prediction's copy of the channels).</summary>
    public void CopyFrom(AnimationChannel other)
    {
        other._records.CopyTo(_records, 0);
        _waiting = other._waiting;
        _hasWaiting = other._hasWaiting;
    }

    private void Shift(AnimationRecord newest)
    {
        _records[2] = _records[1];
        _records[1] = _records[0];
        _records[0] = newest;
    }
}

/// <summary>What a tick of a character's animation reads besides its core and state.</summary>
public readonly record struct AnimationInput(int Clock, Vector3 Velocity, Vector3 Look, bool Player);

/// <summary>
/// The animation of one character on one side (GameClasses.dll 10139C80 with 10137F80, 1013F550,
/// 10137C60, 10137AF0; analysis/gameplay/character.md §Анимация). Once a tick: the server turns the
/// body (<see cref="BodyYaw"/>, which clients get in Anim1) and drops a finished full-body
/// animation; both sides drop a finished replacing one, pick the walk and lay out the channels. At
/// a frame the channels give the layers of the pose.
/// </summary>
public sealed class CharacterAnimator
{
    /// <summary>The waist: channels B and C play the upper body or the legs from their nodes.</summary>
    public const int UpperBodyNode = 9;

    /// <summary>A sequence counts as finished 1/7 s before its end (10137AF0), so the transition ends with it.</summary>
    public const float EndLead = 0.1428571452899856f;

    /// <summary>Layers of a pose at most (10137C60: "Layer array overflow").</summary>
    public const int MaxLayers = 9;

    private readonly AnimationChannel[] _channels = [new(), new(), new()];

    // The NPC's velocity through a critically damped spring (cd+1624…1644), in tenths.
    private Vector3 _smoothed;
    private Vector3 _smoothedRate;

    // The server's turn on the spot (cd+2268 state, cd+2308 target, cd+2296 tick).
    private int _turnState;
    private float _turnTarget;
    private int _turnTick;

    public IReadOnlyList<AnimationChannel> Channels => _channels;

    /// <summary>Скрытые каналы, пружины и поворот серверной анимации для диагностического повтора.</summary>
    public void WriteSimulationState(BinaryWriter writer)
    {
        foreach (var channel in _channels) { channel.WriteSimulationState(writer); }
        Point(_smoothed); Point(_smoothedRate); writer.Write(_turnState); writer.Write(_turnTarget); writer.Write(_turnTick);
        writer.Write(Clock); writer.Write(Walk); writer.Write(BodyYaw); writer.Write(PreviousBodyYaw);
        writer.Write(BodyPitch); writer.Write(PreviousBodyPitch); writer.Write(BodyRoll); writer.Write(PreviousBodyRoll);
        Point(Look); Point(PreviousLook); writer.Write(LookMode); writer.Write(PreviousLookMode); writer.Write(LookBlend);
        void Point(Vector3 point) { writer.Write(point.X); writer.Write(point.Y); writer.Write(point.Z); }
    }

    /// <summary>The walk of the last tick (cd+540).</summary>
    public int Walk { get; private set; } = -1;

    /// <summary>Собственный такт персонажа (cd+40), включая клиентское смещение и предсказание.</summary>
    public int Clock { get; private set; }

    /// <summary>The body's heading in turns in (−0.5, 0.5] (cd+1600); the server's goes to clients in Anim1.</summary>
    public float BodyYaw { get; set; }

    /// <summary>The heading a tick before (cd+1596).</summary>
    public float PreviousBodyYaw { get; private set; }

    /// <summary>Текущий тангаж летуна и предыдущий такт (GC cd+2300/+1604).</summary>
    public float BodyPitch { get; private set; }

    public float PreviousBodyPitch { get; private set; }

    /// <summary>Текущий крен летуна и предыдущий такт (GC cd+2304/+1608).</summary>
    public float BodyRoll { get; private set; }

    public float PreviousBodyRoll { get; private set; }

    /// <summary>The heading of a word of 1/65 536 turns (Anim1, +334), as the server wrote it.</summary>
    public static float HeadingOf(short word) => word / 65536f;

    /// <summary>The word of a heading (slot 58: the cast truncates).</summary>
    public static short WordOf(float heading) => unchecked((short)(long)(heading * 65536.0));

    /// <summary>A client's tick: the heading the server sent; the one before it stays for the frames.</summary>
    public void Receive(float heading)
    {
        PreviousBodyYaw = BodyYaw;
        BodyYaw = heading;
    }

    /// <summary>Becomes a copy of <paramref name="other"/>: channels, springs, turns, headings and look.</summary>
    public void CopyFrom(CharacterAnimator other)
    {
        for (var i = 0; i < _channels.Length; i++)
        {
            _channels[i].CopyFrom(other._channels[i]);
        }

        _smoothed = other._smoothed;
        _smoothedRate = other._smoothedRate;
        _turnState = other._turnState;
        _turnTarget = other._turnTarget;
        _turnTick = other._turnTick;
        Clock = other.Clock;
        Walk = other.Walk;
        BodyYaw = other.BodyYaw;
        PreviousBodyYaw = other.PreviousBodyYaw;
        BodyPitch = other.BodyPitch;
        PreviousBodyPitch = other.PreviousBodyPitch;
        BodyRoll = other.BodyRoll;
        PreviousBodyRoll = other.PreviousBodyRoll;
        Look = other.Look;
        PreviousLook = other.PreviousLook;
        LookMode = other.LookMode;
        PreviousLookMode = other.PreviousLookMode;
        LookBlend = other.LookBlend;
    }

    /// <summary>The look of this tick and of the one before (cd+1664, cd+1648): x, pitch, yaw.</summary>
    public Vector3 Look { get; private set; }

    public Vector3 PreviousLook { get; private set; }

    /// <summary>The look mode (cd+1680), the one before (cd+1684) and how much of it is left (cd+1688).</summary>
    public int LookMode { get; private set; }

    public int PreviousLookMode { get; private set; }

    public float LookBlend { get; private set; }

    /// <summary>A number wrapped into (−0.5, 0.5] as the game does (10137990: the FPU rounds to nearest).</summary>
    public static float WrapHalf(float turns)
    {
        var wrapped = turns - Round(turns - 0.5f);
        return wrapped > 0.5f ? wrapped - 1 : wrapped;
    }

    /// <summary>A number into [0, 1) the game's way: x − round(x − 0.5).</summary>
    public static float Fraction(float turns) => turns - Round(turns - 0.5f);

    /// <summary>The sine ease of a weight (10137960).</summary>
    public static float Smooth(float weight) => (float)((Math.Sin((weight - 0.5) * Math.PI) + 1) * 0.5);

    /// <summary>
    /// Whether an animation still runs <paramref name="seconds"/> after its start (10137AF0): its
    /// time scaled by ANIMTIMESCALE when it asks, plus 1/7 s; a missing one does not.
    /// </summary>
    public static bool IsRunning(IAnimationSource source, int animation, float seconds, float timeScale)
    {
        if (source.Find(animation) is not { } sequence)
        {
            return false;
        }

        if ((sequence.Flags & SequenceFlags.ScaledTime) != 0)
        {
            seconds *= timeScale;
        }

        return sequence.IsRunning(seconds + EndLead);
    }

    /// <summary>
    /// One tick (10139C80). The server (<paramref name="server"/>) turns the body first and clears a
    /// full-body animation that has ended (Anim2), giving back the crouch nocrouch took; both sides
    /// clear a replacing animation that has ended. Then the walk: swimming 237/238, the ladder 239,
    /// falling b+10, crouching b+7/b+8 or at rest b+11 with b+2 over it, standing: run b+3/b+4 above
    /// 0.8·SPEED_FORWARD, walk b+5/b+6 above 0.5, at rest b+1 with b+0 over it (b the weapon's group,
    /// back when the move points behind, the block's own numbers). Then the channels: without a
    /// full-body animation A plays the walk or the replacing one, B the upper body from the waist; with
    /// one it plays on the whole body at rest, on the upper body over the walk otherwise, as its flags
    /// say. Last the look mode from the full-body animation or channel B.
    /// </summary>
    public void Tick(IAnimationSource source, ref ObjectCore core, ref CharacterState state, in AnimationInput input, bool server)
    {
        Clock = input.Clock;
        var flags = core.Flags;
        var crouching = (flags & CharacterFlags.Crouching) != 0 && (flags & CharacterFlags.NoCrouch) == 0;
        PreviousLook = Look;
        Look = input.Look;
        PreviousBodyPitch = WrapHalf(BodyPitch);
        PreviousBodyRoll = WrapHalf(BodyRoll);
        if (server && (flags & CharacterFlags.Spectator) == 0
            && (state.Options & CharacterOptions.Flyer) != 0 && (flags & CharacterFlags.NoGravity) != 0)
        {
            TiltFlyer(ref state, input.Look);
        }
        BodyPitch = state.BodyPitch;
        BodyRoll = state.BodyRoll;
        if (server && (flags & CharacterFlags.Spectator) == 0)
        {
            TurnBody(source, ref core, ref state, input);
        }

        var velocity = input.Player ? input.Velocity : SmoothVelocity(input.Velocity);
        var speed = new Vector2(velocity.X, velocity.Y).Length();
        var direction = state.MoveDirection * 0.00390625f;
        if (direction > 0.26f && direction < 0.74f)
        {
            speed = -speed;
        }

        var fullBody = (int)(ushort)core.Anim2;
        var animationState = CharacterStep.AnimationStateOf(core);
        if ((flags & CharacterFlags.Dead) == 0 && fullBody != 0
            && !IsRunning(source, fullBody, (input.Clock - core.AnimationTick) * 0.05f, state.AnimationTimeScale))
        {
            if (server)
            {
                core.Anim2 = 0;
                core.AnimationTick = input.Clock;
                if ((state.Options & CharacterOptions.NoCrouch) == 0)
                {
                    core.Flags &= ~CharacterFlags.NoCrouch;
                }
            }

            fullBody = 0;
        }

        var replacing = (int)state.ReplacementAnimation;
        if (replacing > 0 && !IsRunning(source, replacing, Math.Max(0, input.Clock - state.ReplacementTick) * 0.05f, state.AnimationTimeScale))
        {
            state.ReplacementAnimation = 0;
            replacing = 0;
        }

        var group = (ushort)core.Anim0 >> 4;
        group = group == 4095 ? 0 : group;
        var block = (flags & CharacterFlags.Blocking) != 0;
        var walkTime = input.Clock + state.WalkPhase;
        var upper = SelectWalk(source, ref state, core, speed, group, crouching, block, animationState, input.Player, out var walk);
        Walk = walk;
        replacing = state.ReplacementAnimation;

        var channelA = _channels[0];
        var channelB = _channels[1];
        var channelC = _channels[2];
        if (fullBody == 0 || (flags & (ObjectFlags)0x2000000) != 0)
        {
            var sinceReplacing = input.Clock - state.ReplacementTick;
            if (IsTurn(replacing))
            {
                channelA.Request(replacing, sinceReplacing, 0, 0);
                if (upper != -1)
                {
                    channelB.Request(upper, walkTime, UpperBodyNode, 0);
                }
                else
                {
                    channelB.Request(Walk, walkTime, UpperBodyNode, 1);
                }

                channelC.Request(AnimationRecord.None, walkTime, 0, 0);
            }
            else if (replacing > 0)
            {
                channelA.Request(replacing, sinceReplacing, 0, 0);
                channelB.Request(replacing, sinceReplacing, UpperBodyNode, 1);
                channelC.Request(AnimationRecord.None, walkTime, 0, 0);
            }
            else if (upper != -1)
            {
                channelA.Request(Walk, walkTime, 0, 0);
                channelB.Request(upper, input.Clock, UpperBodyNode, 1);
                channelC.Request(AnimationRecord.None, walkTime, 0, 0);
            }
            else
            {
                channelA.Request(Walk, walkTime, 0, 0);
                channelB.Request(Walk, walkTime, UpperBodyNode, 1);
                channelC.Request(AnimationRecord.None, walkTime, 0, 0);
            }
        }
        else
        {
            var own = source.Find(fullBody) is { } sequence ? (int)sequence.Flags : 0;
            var legs = (own & 0x10) != 0 ? 1 : 4;
            var under = replacing > 0 ? replacing : Walk;
            var underTime = replacing > 0 ? input.Clock - state.ReplacementTick : walkTime;
            var sinceStart = input.Clock - core.AnimationTick;
            if ((own & 2) == 0 && (MathF.Abs(speed) < 1 || (own & 4) != 0 || animationState == 6))
            {
                channelA.Request(fullBody, sinceStart, 0, 0);
                channelB.Request(fullBody, sinceStart, UpperBodyNode, 0);
                channelC.Request(AnimationRecord.None, walkTime, 0, 0);
            }
            else if (IsTurn(replacing))
            {
                channelA.Request(replacing, input.Clock - state.ReplacementTick, 0, 0);
                channelB.Request(fullBody, sinceStart, UpperBodyNode, 0);
                channelC.Request(AnimationRecord.None, walkTime, 0, 0);
            }
            else if ((own & 8) == 0)
            {
                channelA.Request(fullBody, sinceStart, 0, 0);
                channelB.Request(under, underTime, 2, legs | 0x10);
                channelC.Request(under, underTime, 5, legs);
            }
            else
            {
                channelA.Request(under, underTime, 0, 0);
                channelB.Request(fullBody, sinceStart, UpperBodyNode, 1);
                channelC.Request(AnimationRecord.None, walkTime, 0, 0);
            }
        }

        // Прототип, отличие от оригинала: во всех анимациях ударов режим взгляда 0, и наклон камеры
        // не доходит до корпуса. Удар игрока идёт в режиме 1, как блок. Без ограничения угла.
        var itemFlags = state.WeaponFlags;
        if (input.Player && ((state.WeaponFlags | state.ShieldFlags) & CharacterItemFlags.EvolveClientTrail) != 0)
        {
            itemFlags |= CharacterItemFlags.Aiming;
        }

        UpdateLookMode(source, fullBody, animationState, itemFlags);
    }

    /// <summary>
    /// The layers of a pose at <paramref name="fraction"/> of the tick (10137C60): channels A, B, C,
    /// each from its oldest record to its newest; the newest gains, the others fade within the tick;
    /// the first layer always weighs 1; weights are eased; times run in seconds from the records'
    /// ticks, at ANIMTIMESCALE when a sequence asks, held at the end when it asks; the ladder's by
    /// height. Returns how many layers there are.
    /// <paramref name="timeOffset"/> сдвигает только время анимации в секундах, не веса внутри тика.
    /// </summary>
    public int Layers(IAnimationSource source, float fraction, float height, float timeScale, Span<AnimationLayer> layers, float timeOffset = 0)
    {
        var count = 0;
        foreach (var channel in _channels)
        {
            var records = channel.Records;
            for (var i = 2; i >= 0; i--)
            {
                var record = records[i];
                if (record.Animation == AnimationRecord.None || (i > 0 && record.Weight <= 0))
                {
                    continue;
                }

                if (source.Find(record.Animation) is not { } sequence)
                {
                    continue;
                }

                var seconds = record.Animation == 239 ? MathF.Abs((height + 5000) * 0.037037037f) : ((fraction + record.Time) * 0.05f) + timeOffset;
                if ((sequence.Flags & SequenceFlags.ScaledTime) != 0)
                {
                    seconds *= timeScale;
                }

                if ((sequence.Flags & SequenceFlags.HoldEnd) != 0 && seconds >= sequence.Duration)
                {
                    seconds = sequence.Duration;
                }

                float weight;
                if (count == 0)
                {
                    weight = 1;
                }
                else if (i == 0)
                {
                    weight = MathF.Min(record.Weight + (fraction * 0.35f), 1);
                }
                else
                {
                    var fading = records[0].Weight > 0.99900001f || records[0].Animation == AnimationRecord.None || i != 1;
                    weight = MathF.Max(fading ? record.Weight - (fraction * 0.35f) : record.Weight, 0);
                }

                if (count == MaxLayers)
                {
                    throw new InvalidOperationException($"Layer array overflow. ({count + 1})");
                }

                layers[count++] = new AnimationLayer(sequence, seconds, record.Node, Smooth(weight), (AnimationLayerFlags)record.Flags);
            }
        }

        return count;
    }

    private static bool IsTurn(int animation) => animation is >= 12 and <= 17;

    // The FPU's rounding to nearest (even on a tie), which the game's fistp does.
    private static float Round(float value) => MathF.Round(value, MidpointRounding.ToEven);

    // The walk (cd+540) and the upper body at rest over it, −1 for none.
    private static int SelectWalk(IAnimationSource source, ref CharacterState state, in ObjectCore core, float speed, int group, bool crouching, bool block, int animationState, bool player, out int walk)
    {
        var upper = -1;
        var flags = core.Flags;
        walk = -1;
        int part;
        if ((state.SwimTicks > 0 || animationState == 3) && CharacterStep.ControlModeOf(core) != ControlMode.Ladder)
        {
            walk = MathF.Abs(speed) <= 1 ? 238 : 237;
            return upper;
        }

        if (animationState == 4)
        {
            walk = 239;
            return upper;
        }

        if (animationState == 2 && ((state.Options & CharacterOptions.Flyer) == 0 || (flags & CharacterFlags.NoGravity) == 0))
        {
            walk = group + 10;
            return upper;
        }

        var magnitude = MathF.Abs(speed);
        // A backpedalling player tops at 0.7 of SpeedForward, so the run threshold scales
        // with it: at full speed back the run-back (group+4) is reachable again.
        var run = state.SpeedForward * 0.80000001f * (player && speed <= 0 ? CharacterStep.BackpedalFactor : 1f);
        if (crouching)
        {
            if (magnitude > 1.8f)
            {
                if (block)
                {
                    walk = speed <= 0 ? 242 : 241;
                    return upper;
                }

                part = speed <= 0 ? 8 : 7;
            }
            else
            {
                part = block ? 17 : 2;
                if (source.Find(group + 11) is not null)
                {
                    upper = group + part;
                    part = 11;
                }
            }
        }
        else if (magnitude <= run)
        {
            if (magnitude <= 0.5f)
            {
                part = block ? 0x10 : 0;
                if (source.Find(group + 1) is not null)
                {
                    upper = part + group;
                    part = 1;
                }
            }
            else
            {
                StopTurnOnTheSpot(ref state);
                part = speed <= 0 ? (block ? 19 : 6) : (block ? 18 : 5);
            }
        }
        else
        {
            StopTurnOnTheSpot(ref state);
            part = speed <= 0 ? (block ? 19 : 4) : (block ? 18 : 3);
        }

        walk = part + group;
        return upper;
    }

    // Walking ends a turn on the spot of 14…17 (the old layout's turns).
    private static void StopTurnOnTheSpot(ref CharacterState state)
    {
        if (state.ReplacementAnimation is 14 or 15 or 16 or 17)
        {
            state.ReplacementAnimation = 0;
        }
    }

    // The NPC's velocity smoothed (101521D0 with k = 200 on tenths): the result is the spring's
    // place. The server steps it twice a tick, turning the body and choosing the walk, as the
    // original does.
    private Vector3 SmoothVelocity(Vector3 velocity)
    {
        _smoothed *= 10;
        _smoothedRate *= 10;
        CharacterSprings.Step(ref _smoothed, ref _smoothedRate, velocity * 10, 200);
        _smoothed *= 0.1f;
        _smoothedRate *= 0.1f;
        return _smoothed;
    }

    // The look mode (cd+1680): bits 13–15 of the full-body animation's flags, or of channel B's
    // newest; 1 with an aiming item in hand (cd+1956 & 0x20); 2 on a ladder. A change starts a blend
    // from the old mode (0.35 a tick) unless one runs.
    private void UpdateLookMode(IAnimationSource source, int fullBody, int animationState, byte itemFlags)
    {
        var previous = LookMode;
        var animation = fullBody != 0 ? fullBody : _channels[1].Records[0].Animation;
        LookMode = animation > 0 && animation != AnimationRecord.None && source.Find(animation) is { } sequence ? (int)sequence.Flags >> 13 & 7 : 0;
        if ((itemFlags & CharacterItemFlags.Aiming) != 0)
        {
            LookMode = 1;
        }

        if (animationState == 4)
        {
            LookMode = 2;
        }

        if (previous == LookMode || LookBlend != 0)
        {
            LookBlend = MathF.Max(LookBlend - 0.35f, 0);
        }
        else
        {
            PreviousLookMode = previous;
            LookBlend = 1;
        }
    }

    // GC10138A72–10138D8F: крен от изменения взгляда, тангаж с зоной ±0.05.
    // Оба поля серверные; клиент хранит предыдущий такт для GC1013AA30.
    private void TiltFlyer(ref CharacterState state, Vector3 look)
    {
        var previous = EngineAngles.Matrix(PreviousLook);
        var previousYaw = WrapHalf(-EngineAngles.Turns(previous.M11, previous.M12));
        var yaw = WrapHalf(look.Z);
        var difference = Fraction(yaw + 2 - previousYaw);
        var target = difference > 0.5f
            ? MathF.Min((float)((1.0 - difference) * 10), 0.23999999f)
            : difference < 0.5f ? MathF.Max((float)(difference * -10.0), -0.23999999f) : difference;
        var off = Fraction(state.BodyRoll + 2 - target);
        if (off > 0.5f)
        {
            state.BodyRoll += MathF.Min(MathF.Abs(target - state.BodyRoll), 0.0099999998f);
        }
        else if (off < 0.5f)
        {
            state.BodyRoll -= MathF.Min(MathF.Abs(state.BodyRoll - target), 0.0099999998f);
        }

        off = Fraction(state.BodyPitch + 2 - WrapHalf(look.Y));
        if (off > 0.5f && off < 0.94999999f)
        {
            state.BodyPitch += MathF.Min(0.94999999f - off, 0.050000001f);
        }
        else if (off > 0.050000001f && off < 0.5f)
        {
            state.BodyPitch -= MathF.Min(off - 0.050000001f, 0.050000001f);
        }
        state.BodyPitch = WrapHalf(state.BodyPitch);
        state.BodyRoll = WrapHalf(state.BodyRoll);
    }

    // The body's heading (10137F80). Moving,
    // swimming or on a ladder it turns to the look — by 0.1 a tick when swimming and more than 0.15
    // off; standing it follows the look in quarter turns at 0.025 a tick, starting the turn on the
    // spot (12 or 13) unless crouching. Then, unless turning on the spot: slowly (≤ 2) it turns to
    // the look within 0.15, faster to the velocity's heading (backwards turned round) by 0.1 a tick.
    private void TurnBody(IAnimationSource source, ref ObjectCore core, ref CharacterState state, in AnimationInput input)
    {
        _ = source;
        PreviousBodyYaw = WrapHalf(BodyYaw);
        var lookYaw = WrapHalf(input.Look.Z);
        var crouching = (core.Flags & CharacterFlags.Crouching) != 0;
        var velocity = input.Player ? input.Velocity : SmoothVelocity(input.Velocity);
        var planar = new Vector2(velocity.X, velocity.Y).Length();
        var moving = EngineAngles.Length(core.Velocity) > 0.050000001f;
        var mode = CharacterStep.ControlModeOf(core);
        var swimming = CharacterStep.AnimationStateOf(core) == 3;
        var flying = (state.Options & CharacterOptions.Flyer) != 0 && (core.Flags & CharacterFlags.NoGravity) != 0;
        if (moving || mode == ControlMode.Ladder || flying || swimming)
        {
            if (swimming)
            {
                var off = Fraction(BodyYaw + 2 - lookYaw);
                if (off > 0.5f && off < 0.85000002f)
                {
                    BodyYaw += MathF.Min(0.85000002f - off, 0.1f);
                }
                else if (off > 0.15000001f && off < 0.5f)
                {
                    BodyYaw -= MathF.Min(off - 0.15000001f, 0.1f);
                }
            }
            else
            {
                if (state.ReplacementAnimation is 12 or 13)
                {
                    state.ReplacementAnimation = 0;
                }

                _turnState = 0;
                _turnTick = 0;
            }
        }
        else
        {
            BodyYaw = WrapHalf(BodyYaw);
            var off = Fraction(BodyYaw + 2 - lookYaw);
            var toTarget = Fraction(BodyYaw + 2 - _turnTarget);
            var free = !crouching;
            switch (_turnState)
            {
                case 1:
                    if (MathF.Abs(BodyYaw - _turnTarget) >= 0.0099999998f && MathF.Abs(BodyYaw - lookYaw) >= 0.025f)
                    {
                        if (off >= 0.5f)
                        {
                            if (free && state.ReplacementAnimation is not (12 or 13) && off < 0.89999998f)
                            {
                                CharacterStep.Replace(input.Clock, ref state, 12);
                            }

                            BodyYaw += toTarget >= 0.60000002f ? MathF.Min(0.025f, MathF.Abs(_turnTarget - BodyYaw)) : MathF.Max(0.60000002f - toTarget, 0.025f);
                        }
                        else
                        {
                            _turnTarget = BodyYaw - 0.25f;
                            _turnState = 2;
                        }
                    }
                    else
                    {
                        _turnState = 0;
                        _turnTick = 0;
                    }

                    break;
                case 2:
                    if (MathF.Abs(BodyYaw - _turnTarget) < 0.0099999998f || MathF.Abs(BodyYaw - lookYaw) < 0.025f)
                    {
                        _turnState = 0;
                        _turnTick = 0;
                    }
                    else if (off > 0.5f)
                    {
                        _turnTarget = BodyYaw + 0.25f;
                        _turnState = 1;
                    }
                    else
                    {
                        if (free && state.ReplacementAnimation is not (12 or 13) && off > 0.1f)
                        {
                            CharacterStep.Replace(input.Clock, ref state, 13);
                        }

                        BodyYaw -= toTarget > 0.40000001f ? MathF.Max(toTarget - 0.40000001f, 0.025f) : MathF.Min(0.025f, MathF.Abs(BodyYaw - _turnTarget));
                    }

                    break;
                default:
                    if (off > 0.5f && (off < 0.75f || _turnTick == input.Clock))
                    {
                        _turnState = 1;
                        _turnTarget = BodyYaw + 0.25f;
                        if (state.ReplacementAnimation == 0 && free)
                        {
                            CharacterStep.Replace(input.Clock, ref state, 12);
                        }

                        BodyYaw += MathF.Min(0.025f, MathF.Abs(_turnTarget - BodyYaw));
                    }
                    else if ((off > 0.25f || _turnTick == input.Clock) && off < 0.5f)
                    {
                        _turnState = 2;
                        _turnTarget = BodyYaw - 0.25f;
                        if (state.ReplacementAnimation == 0 && free)
                        {
                            CharacterStep.Replace(input.Clock, ref state, 13);
                        }

                        BodyYaw -= MathF.Min(0.025f, MathF.Abs(BodyYaw - _turnTarget));
                    }

                    break;
            }
        }

        if (flying)
        {
            // GC:10137F80: Hover/малое движение догоняют взгляд, иначе — направление полёта.
            var followsFlight = (state.Options & CharacterOptions.Hover) == 0 && EngineAngles.Length(input.Velocity) >= .5f;
            var heading = followsFlight ? WrapHalf(-EngineAngles.Turns(input.Velocity.X, input.Velocity.Y)) : lookYaw;
            var backwards = state.MoveDirection * .00390625f;
            if (followsFlight && backwards > .25999999f && backwards < .74000001f)
            { heading = WrapHalf(heading + .5f); }
            BodyYaw += Math.Clamp(WrapHalf(heading - BodyYaw), -.1f, .1f);
        }
        else if (state.ReplacementAnimation is not (12 or 13))
        {
            if (planar <= 2)
            {
                if (moving)
                {
                    var off = Fraction(BodyYaw + 2 - WrapHalf(lookYaw));
                    if (off > 0.5f && off < 0.85000002f)
                    {
                        BodyYaw += MathF.Min(0.1f, 0.85000002f - off);
                    }
                    else if (off > 0.15000001f && off < 0.5f)
                    {
                        BodyYaw -= MathF.Min(0.1f, off - 0.15000001f);
                    }
                }
            }
            else
            {
                var look = WrapHalf(lookYaw);
                var heading = WrapHalf(-EngineAngles.Turns(velocity.X, velocity.Y));
                var byInput = state.MoveDirection * 0.00390625f;
                var relative = Fraction(heading + 2 - look);
                var backwards = state.AirTicks <= 2 ? byInput : relative;
                if (backwards > 0.25999999f && backwards < 0.74000001f)
                {
                    heading = WrapHalf(heading + 0.5f);
                }

                var off = Fraction(heading + 2 - BodyYaw);
                if (off > 0.25f && off < 0.75f)
                {
                    if (Fraction(look + 2 - BodyYaw) < 0.5f)
                    {
                        BodyYaw += MathF.Min(off, 0.1f);
                    }
                    else
                    {
                        BodyYaw -= MathF.Min(1 - off, 0.1f);
                    }
                }
                else if (off > 0.5f && off < 1)
                {
                    BodyYaw -= MathF.Min(1 - off, 0.1f);
                }
                else if (off > 0 && off < 0.5f)
                {
                    BodyYaw += MathF.Min(off, 0.1f);
                }
            }
        }

        _turnTarget = WrapHalf(_turnTarget);
        BodyYaw = WrapHalf(BodyYaw);
    }
}
