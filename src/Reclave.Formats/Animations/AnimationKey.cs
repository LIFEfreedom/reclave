using System.Numerics;

namespace Reclave.Formats.Animations;

/// <summary>
/// The event of a key (CXR_Anim_DataKey, MXR.dll 1001EDE0): five 16-bit fields the game reads at
/// the start of the key. <see cref="Type"/> opens and closes hit windows, marks combo points and
/// drives attached models, <see cref="C"/> and <see cref="D"/> are its parameters, <see cref="Sound"/>
/// names a sound; <see cref="A"/> is a 0/1 flag the game never reads. See
/// analysis/gameplay/character.md (events in animations).
/// </summary>
public readonly record struct AnimationEvent(int A, int Type, int C, int D, int Sound)
{
    public bool IsEmpty => A == 0 && Type == 0 && C == 0 && D == 0 && Sound == 0;
}

/// <summary>
/// One key of a sequence (CXR_Anim_Keyframe::Read, MXR.dll 1001F0E0): how long it lasts, its event
/// and the value of every track at its start. Rotations are unit quaternions with w ≥ 0 in the
/// engine's convention (<see cref="EngineRotation"/>); moves are translations of the move tracks.
/// </summary>
public sealed class AnimationKey
{
    internal AnimationKey(int version, float duration, string label, AnimationEvent @event, Quaternion[] rotations, Vector3[] moves)
    {
        Version = version;
        Duration = duration;
        Label = label;
        Event = @event;
        Rotations = rotations;
        Moves = moves;
    }

    /// <summary>As stored: the low 16 bits are 0x100 to 0x103; for 0x103, bits 16 to 23 are the rotation format.</summary>
    public int Version { get; }

    /// <summary>How rotations were stored: 0 or 1 quaternions, 2 to 4 packed angles.</summary>
    public int RotationFormat => (Version & 0xFFFF) == 0x103 ? (Version >> 16) & 0xFF : Version & 0xFF;

    /// <summary>Seconds from this key to the next one (the last key: how long it holds).</summary>
    public float Duration { get; }

    /// <summary>The animator's label; the game does not read it.</summary>
    public string Label { get; }

    public AnimationEvent Event { get; }

    public Quaternion[] Rotations { get; }

    public Vector3[] Moves { get; }
}
