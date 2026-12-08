using System.Numerics;

namespace Reclave.Formats.Animations;

/// <summary>Flags of a sequence; see analysis/formats/xsa.md (sequence flags).</summary>
[Flags]
public enum SequenceFlags
{
    None = 0,

    /// <summary>Keys LoopStart up to LoopEnd repeat (MXR).</summary>
    Loop = 0x1,

    /// <summary>The game never plays it on the whole body, even at rest (GameClasses 10139C80).</summary>
    NotFullBodyAtRest = 0x2,

    /// <summary>The game always plays it on the whole body.</summary>
    AlwaysFullBody = 0x4,

    /// <summary>The game plays it on the upper body only, over walking.</summary>
    UpperBodyOnly = 0x8,

    /// <summary>The legs over it follow in model space (layer flag 0x1) instead of by yaw (0x4).</summary>
    LegsInModelSpace = 0x10,

    /// <summary>Written by the tool with rotation format 4.</summary>
    ShortAngles = 0x40,

    /// <summary>Time runs at the ANIMTIMESCALE of the item in hand.</summary>
    ScaledTime = 0x100,

    /// <summary>Time stops at the end instead of running on (the sequence stays "running").</summary>
    HoldEnd = 0x200,

    /// <summary>Bits 13 to 15 are the character's look mode.</summary>
    LookModeLow = 0x2000,

    LookModeMiddle = 0x4000,

    LookModeHigh = 0x8000,
}

/// <summary>
/// One sequence of an animation set (CXR_Anim_SequenceCompact, MXR.dll 10021910): keys that follow
/// each other by their durations, an optional loop from key <see cref="LoopStart"/> to key
/// <see cref="LoopEnd"/> and the engine's evaluation of all tracks at a time in seconds. Loop
/// bounds, times and the duration are set up as CXR_Anim_SequenceData::Initialize (1001B900) does.
/// See analysis/formats/xsa.md.
/// </summary>
public sealed class AnimationSequence
{
    /// <summary>
    /// FindFrame (1001B9C0): a key is left once the time comes within this of its end, so a key
    /// that starts this little after a time counts as starting at it.
    /// </summary>
    public const float Epsilon = 0.000099999997f;

    private readonly AnimationKey[] _keys;

    internal AnimationSequence(int version, int flags, int loopStart, int loopEnd, AnimationKey[] keys)
    {
        Version = version;
        _keys = keys;
        loopStart = Math.Max(loopStart, 0);
        loopEnd = Math.Max(loopEnd, 0);
        if ((flags & (int)SequenceFlags.Loop) != 0 && loopStart == loopEnd)
        {
            flags &= ~(int)SequenceFlags.Loop;
            loopStart = 0;
            loopEnd = 0;
        }

        if (keys.Length > 0)
        {
            loopStart = Math.Min(loopStart, keys.Length - 1);
            loopEnd = Math.Min(loopEnd, keys.Length - 1);
        }

        // Summed in float in key order, as the engine does.
        float loopStartTime = 0, loopEndTime = 0, duration = 0;
        for (var i = 0; i < keys.Length; i++)
        {
            loopStartTime += i < loopStart ? keys[i].Duration : 0;
            loopEndTime += i < loopEnd ? keys[i].Duration : 0;
            duration += keys[i].Duration;
        }

        Flags = (SequenceFlags)flags;
        LoopStart = loopStart;
        LoopEnd = loopEnd;
        LoopStartTime = loopStartTime;
        LoopEndTime = loopEndTime;
        Duration = duration;
    }

    /// <summary>0x100 or 0x101; both read the same.</summary>
    public int Version { get; }

    /// <summary>The flags after Initialize, which drops the loop bit of an empty loop range.</summary>
    public SequenceFlags Flags { get; }

    public bool Loops => (Flags & SequenceFlags.Loop) != 0;

    public int LoopStart { get; }

    /// <summary>The key the loop jumps back from; it is never shown itself.</summary>
    public int LoopEnd { get; }

    /// <summary>Seconds to the start of key <see cref="LoopStart"/>.</summary>
    public float LoopStartTime { get; }

    /// <summary>Seconds to the start of key <see cref="LoopEnd"/>.</summary>
    public float LoopEndTime { get; }

    /// <summary>The sum of all key durations, the last key's included.</summary>
    public float Duration { get; }

    public IReadOnlyList<AnimationKey> Keys => _keys;

    /// <summary>Rotation tracks the sequence gives: those of key 0 (Eval, 1001D2B0).</summary>
    public int RotationTracks => _keys.Length > 0 ? _keys[0].Rotations.Length : 0;

    public int MoveTracks => _keys.Length > 0 ? _keys[0].Moves.Length : 0;

    /// <summary>
    /// Still running at <paramref name="time"/> (1001BBE0): it loops, holds its end, or the time is
    /// below the duration. The game treats a sequence as finished when time + 1/7 s is not running.
    /// </summary>
    public bool IsRunning(float time) =>
        (Flags & (SequenceFlags.Loop | SequenceFlags.HoldEnd)) != 0 || time < Duration;

    /// <summary>
    /// The key shown at <paramref name="time"/> and the seconds since its start (FindFrame,
    /// 1001B9C0). Inside the loop the time wraps into [LoopStartTime, LoopEndTime); past the end of
    /// a sequence without a loop the last key holds.
    /// </summary>
    public (int Key, float Time) FindFrame(float time)
    {
        if (_keys.Length == 0)
        {
            return (0, 0);
        }

        var local = time;
        var key = 0;
        if (Loops)
        {
            if (time > LoopStartTime)
            {
                // fmod, the sign of the dividend; the engine subtracts in extended precision.
                local = (float)(((double)time - LoopStartTime) % ((double)LoopEndTime - LoopStartTime));
                key = LoopStart;
            }
        }
        else if (time >= Duration)
        {
            return (_keys.Length - 1, 0);
        }

        while (local + Epsilon > _keys[key].Duration)
        {
            local -= _keys[key].Duration;
            if (key + 1 >= _keys.Length)
            {
                break;
            }

            key++;
        }

        return (key, local);
    }

    /// <summary>
    /// All tracks at <paramref name="time"/> seconds (Eval, 1001D2B0): as many rotation and move
    /// tracks as the spans hold. Tracks beyond those of key 0 are the identity and zero. Rotations
    /// follow a cubic Hermite curve through the keys with the engine's tangents (1001C1E0), moves the
    /// same curve without the sign handling (1001CB60).
    /// </summary>
    public void Evaluate(float time, Span<Quaternion> rotations, Span<Vector3> moves)
    {
        var rotationCount = Math.Min(rotations.Length, RotationTracks);
        var moveCount = Math.Min(moves.Length, MoveTracks);
        rotations[rotationCount..].Fill(Quaternion.Identity);
        moves[moveCount..].Clear();
        if (_keys.Length == 0)
        {
            return;
        }

        var (a, b, c, d, e, f, local) = GetFrames(time);
        var keyA = Key(a);
        var keyB = Key(b);
        var keyC = Key(c);
        var keyD = Key(d);
        var keyE = Key(e);
        var keyF = Key(f);
        var t = local / keyB.Duration;
        var weightA = keyB.Duration / keyA.Duration * 0.5f;
        var weightB = keyB.Duration / keyB.Duration * 0.5f;
        var weightD = keyB.Duration / keyD.Duration * 0.5f;
        var weightE = keyB.Duration / keyE.Duration * 0.5f;
        for (var i = 0; i < rotationCount; i++)
        {
            rotations[i] = HermiteRotation(
                keyA.Rotations[i], keyB.Rotations[i], keyC.Rotations[i], keyD.Rotations[i], keyE.Rotations[i], keyF.Rotations[i],
                t, weightA, weightB, weightD, weightE);
        }

        for (var i = 0; i < moveCount; i++)
        {
            moves[i] = HermiteMove(
                keyA.Moves[i], keyB.Moves[i], keyC.Moves[i], keyD.Moves[i], keyE.Moves[i], keyF.Moves[i],
                t, weightA, weightB, weightD, weightE);
        }
    }

    /// <summary>
    /// The next key with an event in the fields of <paramref name="mask"/> (FindEvent, 1001BC10;
    /// 1 the label, 2 A, 4 Type, 8 C, 0x10 D, 0x20 Sound) whose start lies at or before
    /// <paramref name="until"/>, searching from <paramref name="cursor"/>. The cursor moves to the
    /// end of the key returned, or of the keys passed.
    /// </summary>
    public int? FindEvent(ref float cursor, float until, int mask)
    {
        var (key, local) = FindFrame(cursor);
        if (local > Epsilon)
        {
            cursor -= local;
            cursor += Key(key).Duration;
            key++;
        }

        if (cursor > until)
        {
            return null;
        }

        while (key < _keys.Length)
        {
            var found = _keys[key++];
            cursor += found.Duration;
            var e = found.Event;
            if (((mask & 1) != 0 && found.Label.Length > 0) || ((mask & 2) != 0 && e.A != 0) || ((mask & 4) != 0 && e.Type != 0) ||
                ((mask & 8) != 0 && e.C != 0) || ((mask & 0x10) != 0 && e.D != 0) || ((mask & 0x20) != 0 && e.Sound != 0))
            {
                return key - 1;
            }

            if (cursor > until)
            {
                return null;
            }
        }

        return null;
    }

    // GetFrames (1001BAC0): B is the key shown and E the one after it, A/C and D/F their neighbours.
    // In a loop key LoopEnd stands for key LoopStart. The first key's missing predecessor is its
    // successor; the last key's neighbours are itself.
    private (int A, int B, int C, int D, int E, int F, float Local) GetFrames(float time)
    {
        var count = _keys.Length;
        var (b, local) = FindFrame(time);
        var e = Math.Min(b + 1, count - 1);
        if (Loops)
        {
            b = b == LoopEnd ? LoopStart : b;
            e = e == LoopEnd ? LoopStart : e;
        }

        var a = b - 1 >= 0 ? b - 1 : b + 1;
        var d = e - 1 >= 0 ? e - 1 : e + 1;
        var c = Math.Min(b + 1, count - 1);
        var f = Math.Min(e + 1, count - 1);
        if (b == count - 1)
        {
            a = c = b;
        }

        if (e == count - 1)
        {
            d = f = e;
        }

        return (a, b, c, d, e, f, local);
    }

    // GetFrame (10020490) wraps the index into the key range.
    private AnimationKey Key(int index)
    {
        var count = _keys.Length;
        index = index < 0 ? count + index : index;
        return _keys[index >= count ? index % count : index];
    }

    private static Quaternion HermiteRotation(
        Quaternion a, Quaternion b, Quaternion c, Quaternion d, Quaternion e, Quaternion f,
        float t, float weightA, float weightB, float weightD, float weightE)
    {
        // The A·B and D·E branches take −(A + B), the opposite of the usual hemisphere flip; kept.
        var tangentB = (Quaternion.Dot(a, b) >= 0 ? b - a : -(a + b)) * weightA;
        tangentB = Quaternion.Dot(b, c) >= 0 ? tangentB + ((c - b) * weightB) : tangentB - ((c + b) * weightB);
        var tangentE = (Quaternion.Dot(d, e) >= 0 ? e - d : -(d + e)) * weightD;
        tangentE = Quaternion.Dot(e, f) >= 0 ? tangentE + ((f - e) * weightE) : tangentE - ((f + e) * weightE);
        if (Quaternion.Dot(b, e) < 0)
        {
            e = -e;
            tangentE = -tangentE;
        }

        var c2 = ((e - b) * 3) - (tangentB + tangentB) - tangentE;
        var c3 = (c2 + c2 + tangentB - tangentE) * -0.33333334f;
        var q = (c3 * (t * t * t)) + (tangentB * t) + (c2 * (t * t)) + b;
        var length = MathF.Sqrt(Quaternion.Dot(q, q));
        return length != 0 ? q * (1 / length) : q;
    }

    private static Vector3 HermiteMove(
        Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 e, Vector3 f,
        float t, float weightA, float weightB, float weightD, float weightE)
    {
        var tangentB = ((b - a) * weightA) + ((c - b) * weightB);
        var tangentE = ((e - d) * weightD) + ((f - e) * weightE);
        var c2 = ((e - b) * 3) - (tangentB + tangentB) - tangentE;
        var c3 = (c2 + c2 + tangentB - tangentE) * -0.33333334f;
        return (c3 * (t * t * t)) + (tangentB * t) + (c2 * (t * t)) + b;
    }
}
