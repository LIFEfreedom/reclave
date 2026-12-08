using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Animations;
using Reclave.Formats.Sounds;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

/// <summary>
/// The sounds a client plays itself for a character, once a tick (1013BF40, 10139AD0 → 1014CC90;
/// analysis/gameplay/sounds.md §События анимаций): the events of the tick's window [t, t + 0.05) of
/// the replacing animation, else of the walk — the walk's time with its phase, as its pose has it
/// (Р15: the original took the clock without the phase, and the steps fell out of step with the
/// feet) —, and the last event of the full-body animation, which sounds only with a model in hand.
/// An event 1–4 plays the weapon's SOUND_ANIMn, 11–14 the shield's; any other, or one of those
/// without a sound, the character's dialogue line of that number. All at the head, the feet +
/// 1.7·PHYS_HEIGHT (1014C150), on channel 1.
/// </summary>
public sealed partial class CharacterSounds
{
    private const float TickSeconds = 0.05f;

    // The full-body animation's event cursor (the item model's +80…+88, 10131CB0), the tick it
    // started at, and whether its end was given.
    private int _fullBody = -1;
    private float _fullBodyStart;
    private float _fullBodyTime;
    private float _cursor;
    private bool _ended;

    public void CopyFrom(CharacterSounds other)
    {
        _fullBody = other._fullBody;
        _fullBodyStart = other._fullBodyStart;
        _fullBodyTime = other._fullBodyTime;
        _cursor = other._cursor;
        _ended = other._ended;
        _waterTime = other._waterTime;
    }

    /// <summary>
    /// The tick's events of a character at <paramref name="clock"/> whose walk is
    /// <paramref name="walk"/>, standing at <paramref name="feet"/>; <paramref name="output"/> null
    /// moves the cursors and plays nothing (a prediction's frame seen before).
    /// </summary>
    public void Tick(ISoundOutput? output, MapResources resources, IAnimationSource source, Dialogue? dialogue, in ObjectCore core, in CharacterState state, int walk, int clock, Vector3 feet) =>
        Tick(output, resources, source, dialogue, core, state, walk, clock, feet, (int)core.Anim2, core.AnimationTick);

    /// <summary>
    /// The same with the full-body animation as it was before the tick's animation: a copy whose
    /// animator ends it on the server's side (the prediction) has cleared Anim2 by now, and its end's
    /// events go first, as 10139C80 gives them before it clears the animation.
    /// </summary>
    public void Tick(ISoundOutput? output, MapResources resources, IAnimationSource source, Dialogue? dialogue, in ObjectCore core, in CharacterState state, int walk, int clock, Vector3 feet, int fullBody, float fullBodyStart)
    {
        var head = feet + new Vector3(0, 0, 2 * state.Height * 0.85000002f);
        var play = new Player(output, resources, dialogue, state, head);
        var replacing = (int)state.ReplacementAnimation;
        if (replacing != 0 && (core.Flags & (CharacterFlags.Noclip | CharacterFlags.Spectator)) == 0 && source.Find(replacing) is { } sequence)
        {
            var t = (clock - state.ReplacementTick) * TickSeconds;
            if (sequence.IsRunning(t))
            {
                Window(sequence, t, (clock + 1 - state.ReplacementTick) * TickSeconds, play);
            }
        }

        if ((core.Flags & (CharacterFlags.Ghost | CharacterFlags.Noclip | CharacterFlags.Spectator)) == 0 && replacing == 0 && walk >= 0 && source.Find(walk) is { } walking)
        {
            // Climbing up steps by the height, and only while moving (|v|² ≥ 0.25).
            var climbing = walk == 239;
            if (!climbing || core.Velocity.LengthSquared() >= 0.25f)
            {
                var t = climbing ? MathF.Abs((feet.Z + 5000) * 0.037037037f) : (clock + state.WalkPhase) * TickSeconds;
                Window(walking, t, climbing ? t + TickSeconds : (clock + 1 + state.WalkPhase) * TickSeconds, play);
            }
        }

        FullBody(source, fullBody, fullBodyStart, state, clock, play);
    }

    // 1013BF40's loop: the events whose key starts within [t, until) — the first search asks for the
    // A and sound fields, the next ones for type, C, D and sound, as the original does. The next
    // tick's window starts at this one's end, worked out the same way, and the search counts a key
    // starting a little after a time as starting at it: so a key starting that little before the
    // end belongs to the next window only. The original's own end let both windows take a key on the
    // tick's border, and its sound played twice (Р15, sounds.md §События анимаций).
    private static void Window(AnimationSequence sequence, float t, float until, Player play)
    {
        var cursor = t;
        for (var key = sequence.FindEvent(ref cursor, until, 0x22); key is { } found; key = sequence.FindEvent(ref cursor, until, 0x3C))
        {
            var start = cursor - sequence.Keys[found].Duration;
            if (start >= until - AnimationSequence.Epsilon)
            {
                break;
            }

            play.Event(sequence.Keys[found].Event.Sound);
        }
    }

    // 10139AD0 → 10131CB0: with a model in hand, the full-body animation's events up to half a tick
    // past the tick — the cursor starts again with another animation or a time more than 0.3 s
    // back —, the last of them sounding; once it ends, what was left of it, once (10139C80).
    private void FullBody(IAnimationSource source, int animation, float started, in CharacterState state, int clock, Player play)
    {
        if (animation != _fullBody || started != _fullBodyStart)
        {
            _fullBody = animation;
            _fullBodyStart = started;
            _fullBodyTime = 0;
            _cursor = 0;
            _ended = false;
        }

        if (animation <= 0 || _ended || source.Find(animation) is not { } sequence)
        {
            return;
        }

        var t = (clock - started + 0.5f) * TickSeconds;
        if ((sequence.Flags & SequenceFlags.ScaledTime) != 0)
        {
            t *= state.AnimationTimeScale;
        }

        _ended = !CharacterAnimator.IsRunning(source, animation, (clock - started) * TickSeconds, state.AnimationTimeScale);
        Events(sequence, _ended ? sequence.Duration : t, state, play);
    }

    private void Events(AnimationSequence sequence, float t, in CharacterState state, Player play)
    {
        if (state.WeaponModel == 0)
        {
            return;
        }

        if (_fullBodyTime - t > 0.30000001f)
        {
            _cursor = 0;
        }

        _fullBodyTime = t;
        var sound = 0;
        for (var key = sequence.FindEvent(ref _cursor, t, 0x3C); key is { } found; key = sequence.FindEvent(ref _cursor, t, 0x3C))
        {
            if (sequence.Keys[found].Event.Sound is var e and not 0)
            {
                sound = e;
            }
        }

        if (sound != 0)
        {
            play.Event(sound);
        }
    }

    // 1014CC90: an event's number as a sound — an item's, else the dialogue's line.
    private readonly struct Player(ISoundOutput? output, MapResources resources, Dialogue? dialogue, CharacterState state, Vector3 head)
    {
        public void Event(int e)
        {
            if (e == 0 || output is null)
            {
                return;
            }

            var item = e switch
            {
                1 => state.WeaponSound1,
                2 => state.WeaponSound2,
                3 => state.WeaponSound3,
                4 => state.WeaponSound4,
                11 => state.ShieldSound1,
                12 => state.ShieldSound2,
                13 => state.ShieldSound3,
                14 => state.ShieldSound4,
                _ => 0,
            };
            var name = item != 0 ? ResourceNames.Rest(resources.NameOf(item)) : dialogue?.Find(e)?.Sound ?? "";
            if (name.Length > 0)
            {
                output.PlayOwn(name, head);
            }
        }
    }
}
