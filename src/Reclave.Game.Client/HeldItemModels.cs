using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Animations;
using Reclave.Formats.Models;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

/// <summary>
/// The client's part of an item in a character's hand (CAutoVar_AttachModel, cd+1860 for the weapon,
/// cd+1972 for the shield; analysis/work/stage57/research-carriers.md §A6, §D): slot 0 the item's
/// model, slots 1…3 its ATTACHMODEL0…2; the instance of each slot's model, made when the slot gets
/// another model (10132340 on the client: no owner, vt+24(model, 0, 0)); the slots' states, which
/// the server does not send — the events of the full-body animation set them (10131CB0: type 1 → 1,
/// 2 → 0, 10 → its C, the same into all four) and a slot's COLORS3 is its state; once a tick the
/// instances that want it get the item's matrix (10132C80).
/// </summary>
public sealed class HeldItemModels : IDisposable
{
    /// <summary>anim0 of an item's attach models (10132910): 0x203, whatever the model.</summary>
    public const short AttachAnimation = 0x203;

    // The event fields the cursor looks at (type, C, D, sound), as 10131CB0 asks.
    private const int EventMask = 0x3C;

    private readonly int[] _models = new int[4];
    private readonly IModelInstance?[] _instances = new IModelInstance?[4];
    private readonly uint[] _states = new uint[4];

    // The full-body animation's event cursor (+80…+88): the animation and the tick it started at,
    // the last time looked at, the cursor, and whether its end was given.
    private int _animation = -1;
    private float _started;
    private float _time;
    private float _cursor;
    private bool _ended;

    /// <summary>The model of a slot as the last tick saw it.</summary>
    public int Model(int slot) => _models[slot];

    /// <summary>The state of a slot (+16 + 4·slot): 0 until an event of the full-body animation sets it.</summary>
    public uint State(int slot) => _states[slot];

    /// <summary>The instance of a slot's model, or null.</summary>
    public IModelInstance? Instance(int slot) => _instances[slot];

    /// <summary>The instance of a slot if it was made for <paramref name="model"/>, or null.</summary>
    public IModelInstance? InstanceOf(int slot, int model) => _models[slot] == model ? _instances[slot] : null;

    /// <summary>Whether any slot keeps an instance.</summary>
    public bool HasInstances => _instances[0] is not null || _instances[1] is not null || _instances[2] is not null || _instances[3] is not null;

    /// <summary>The item's model and its attach models as the character's state has them now.</summary>
    public void SetModels(ClientWorld world, int item, int attach0, int attach1, int attach2)
    {
        Set(world, 0, item);
        Set(world, 1, attach0);
        Set(world, 2, attach1);
        Set(world, 3, attach2);
    }

    /// <summary>
    /// 10131CB0's states by the tick of a character at <paramref name="clock"/> (its own tick) whose
    /// full-body animation is <paramref name="animation"/> since <paramref name="started"/>: the
    /// events up to half a tick past it — the cursor starts again with another animation or a time
    /// more than 0.3 s back —, the end's once (10139C80). Nothing without a model in hand; without a
    /// full-body animation the cursor starts again and the states stay (10131B60).
    /// </summary>
    public void Events(IAnimationSource source, int animation, float started, in CharacterState state, int clock)
    {
        if (_models[0] == 0)
        {
            return;
        }

        if (animation <= 0)
        {
            _animation = -1;
            _time = 0;
            _cursor = 0;
            return;
        }

        if (animation != _animation || started != _started)
        {
            _animation = animation;
            _started = started;
            _time = 0;
            _cursor = 0;
            _ended = false;
        }

        if (_ended || source.Find(animation) is not { } sequence)
        {
            return;
        }

        var t = (clock - started + 0.5f) * 0.05f;
        if ((sequence.Flags & SequenceFlags.ScaledTime) != 0)
        {
            t *= state.AnimationTimeScale;
        }

        _ended = !CharacterAnimator.IsRunning(source, animation, (clock - started) * 0.05f, state.AnimationTimeScale);
        if (_ended)
        {
            t = sequence.Duration;
        }

        if (_time - t > 0.30000001f)
        {
            _cursor = 0;
        }

        _time = t;
        for (var key = sequence.FindEvent(ref _cursor, t, EventMask); key is { } found; key = sequence.FindEvent(ref _cursor, t, EventMask))
        {
            var e = sequence.Keys[found].Event;
            uint? value = e.Type switch
            {
                10 => (uint)(ushort)e.C,
                1 => 1,
                2 => 0,
                _ => null,
            };
            if (value is { } set)
            {
                Array.Fill(_states, set);
            }
        }
    }

    /// <summary>
    /// 10132C80: every instance that wants it (<see cref="IModelInstance.NeedsRefresh"/>) gets
    /// <paramref name="owner"/>, its own tick <paramref name="clock"/>, the item's matrix — worked out
    /// once, when the first one wants it, from <paramref name="state"/>; none, none refreshed — and its
    /// slot's state. A character refreshes both hands every tick: <paramref name="itemMatrix"/> is meant
    /// to be static, a capturing lambda was an allocation each (ReviewV4 #242).
    /// </summary>
    public void Refresh<TState>(ClientObject owner, ClientWorld world, int clock, TState state, Func<TState, Matrix4x4?> itemMatrix)
    {
        Matrix4x4? matrix = null;
        var computed = false;
        for (var slot = 0; slot < 4; slot++)
        {
            if (_instances[slot] is not { } instance || !instance.NeedsRefresh(owner, world))
            {
                continue;
            }

            if (!computed)
            {
                matrix = itemMatrix(state);
                computed = true;
            }

            if (matrix is not { } m)
            {
                return;
            }

            instance.Refresh(new ModelInstanceRefresh(owner, world, clock, m, 1, _states[slot]));
        }
    }

    /// <summary>
    /// The item's own state (101327A0): time0 the character's time, COLORS0 its opacity in the high
    /// byte, COLORS3 slot 0's state, slot 0's instance.
    /// </summary>
    public ModelAnimation ItemState(int model, float time, byte alpha) => new()
    {
        Time0 = time,
        Colors0 = ((uint)alpha << 24) | 0xFFFFFF,
        Colors3 = _states[0],
        Slot = 0,
        Instance = InstanceOf(0, model),
    };

    /// <summary>
    /// The state of attach model <paramref name="slot"/> (1…3, 10132910): time0 the character's time,
    /// anim0 <see cref="AttachAnimation"/>, ANIMATTR0/1 the item's ATTACHANGLES about Y and Z (a side
    /// effect of the original's layout, kept), COLORS0 the light byte in the high byte — a staff's
    /// magic light, 255 for any other item —, COLORS3 the slot's state, the item model's skeleton
    /// (the points a blade's trail runs between) and the slot's instance.
    /// </summary>
    public ModelAnimation AttachState(int slot, int model, float time, float turnsY, float turnsZ, byte light, Skeleton? skeleton) => new()
    {
        Time0 = time,
        Anim0 = AttachAnimation,
        Attribute0 = turnsY,
        Attribute1 = turnsZ,
        Colors0 = ((uint)light << 24) | 0xFFFFFF,
        Colors3 = _states[slot],
        Slot = slot,
        Instance = InstanceOf(slot, model),
        Skeleton = skeleton,
    };

    public void Dispose()
    {
        for (var slot = 0; slot < 4; slot++)
        {
            _instances[slot]?.Dispose();
            _instances[slot] = null;
            _models[slot] = 0;
        }
    }

    private void Set(ClientWorld world, int slot, int model)
    {
        if (_models[slot] == model)
        {
            return;
        }

        _instances[slot]?.Dispose();
        _instances[slot] = null;
        _models[slot] = model;
        if (model > 0 && world.Models.Find(world.Resources, model) is { } found)
        {
            _instances[slot] = found.CreateInstance(new ModelInstanceRequest(world, null, slot, model, world.Resources.NameOf(model)));
        }
    }
}
