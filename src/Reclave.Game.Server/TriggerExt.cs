using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;

namespace Reclave.Game.Server;

/// <summary>TRIGGERFLAGS of <c>trigger_ext</c> (+516).</summary>
[Flags]
public enum TriggerExtFlags
{
    None = 0,

    /// <summary>Fire sends IMPULSE to TARGETS (TARGETS sets it).</summary>
    Impulse = 0x1,

    /// <summary>The delayed part sends IMPULSE_DELAYED to TARGETS.</summary>
    ImpulseDelayed = 0x2,

    Visible = 0x4,
    GamePhysics = 0x8,

    /// <summary>Removed once it has fired (and its delay ran out).</summary>
    Once = 0x10,

    /// <summary>One random instant message instead of all; one random delayed message too.</summary>
    Random = 0x20,

    /// <summary>Projectiles hit it and damage destroys it.</summary>
    Destroyable = 0x40,

    /// <summary>Does nothing until 0x100B spawns it.</summary>
    Waitspawn = 0x80,
}

/// <summary>
/// <c>trigger_ext</c>, the level's main switch (CWObject_Trigger_Ext, GameClasses.dll 1006C3E0,
/// 1006D2F0, 1006CA60, 1006C8D0, 1006C750, 1006CC10, 1006CF30; analysis/gameplay/objects.md
/// §trigger_ext): set off by an impulse, by a notification from its volume — only for objects named
/// in INTERSECTOBJECTS when there are any — or by use, it sends its instant messages (MESSAGE,
/// MESSAGE_INSTANT*, in key order) and IMPULSE to TARGETS, and DELAY ticks later its delayed ones;
/// while the delay runs it cannot fire again. DELAY −1 fires once and never runs the delayed part. A
/// destroyable one takes damage (MESSAGE_DAMAGED*), and at no hit points fires, tells its
/// LINKEDTRIGGERS and goes. LIGHTID makes it a light switch the client sees in its flags.
/// </summary>
public class TriggerExtObject : ServerObject
{
    /// <summary>Client flag: the trigger switches a light of the level (LIGHTID, LIGHTSTATE_INITIAL).</summary>
    public const ObjectFlags LightSwitch = (ObjectFlags)0x10000;

    /// <summary>Client flag: the light is on.</summary>
    public const ObjectFlags LightOn = (ObjectFlags)0x20000;

    private static readonly System.Collections.Immutable.ImmutableArray<string> FlagNames =
        ["Impulse", "Impulse_Delayed", "Visible", "GamePhysics", "Once", "Random", "Destroyable", "Waitspawn"];

    private readonly List<string> _targets = [];
    private readonly List<string> _linked = [];
    private readonly List<string> _intersectObjects = [];
    private readonly List<SimpleMessage> _instant = [];
    private readonly List<SimpleMessage> _delayed = [];
    private readonly List<SimpleMessage> _damaged = [];
    private int _impulse;
    private int _impulseDelayed;
    private int _delay;
    private int _counter;
    // ReviewV5 #252 (W5-1): Fire stores the activator before anything reads it
    // (ReviewV6 #285, W6-6: the (0, 0) field initializer never survived to a read;
    // 100181A0 belongs to Attach). Index 0 is the original "no activator".
    private ObjectReference _activator;

    /// <summary>The player whose doing the delayed part is, while the delay runs.</summary>
    internal ScriptLead Lead { get; private set; }

    private int _brush = -1;
    private int _hitPoints = 5;
    private int _maxHitPoints = 5;
    private int _minDamage;
    private int _maxDamage = -1;
    private int _maxDamageType;
    private DamageType _specialDamage;
    private string? _useObject;
    private bool _busy;

    public TriggerExtObject()
    {
        IntersectNotify = CollisionFlags.Character;
    }

    public TriggerExtFlags Flags { get; set; }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write((int)Flags); writer.Write(_counter); writer.Write(_activator.Index); writer.Write(_activator.Generation); writer.Write(_brush);
        writer.Write(Lead.Player?.Slot ?? -1);
        writer.Write(_hitPoints); writer.Write(_busy);
    }

    /// <summary>AUTOTARGETNAME: what the HUD calls an aim target, upper case, at most 31 characters (in the data words).</summary>
    public string AutoTargetName
    {
        get
        {
            Span<byte> bytes = stackalloc byte[32];
            for (var word = 0; word < 8; word++)
            {
                BitConverter.TryWriteBytes(bytes[(word * 4)..], Core.Data(word));
            }

            var end = bytes.IndexOf((byte)0);
            return System.Text.Encoding.ASCII.GetString(end < 0 ? bytes : bytes[..end]);
        }

        private set
        {
            Span<byte> bytes = stackalloc byte[32];
            System.Text.Encoding.ASCII.GetBytes(value.AsSpan(0, Math.Min(value.Length, 31)), bytes);
            for (var word = 0; word < 8; word++)
            {
                Core.SetData(word, BitConverter.ToInt32(bytes[(word * 4)..]));
            }
        }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value;
        switch (key)
        {
            case "BSPMODELINDEX":
                _brush = KeyFlags.Number(value);
                return true;
            case "MESSAGE":
                _instant.Add(SimpleMessage.Parse(value, World.NamePrefix));
                return true;
            case "DELAY":
                _delay = KeyFlags.Ticks(value);
                _delay = _delay < 0 ? -1 : _delay;
                return true;
            case "TRIGGERFLAGS":
                Flags |= (TriggerExtFlags)KeyFlags.Parse(value, FlagNames);
                return true;
            case "MAXDAMAGETYPE":
                _maxDamageType = KeyFlags.Number(value);
                return true;
            case "INTERSECTIONFLAGS":
                IntersectNotify = (CollisionFlags)KeyFlags.Parse(value, PhysicsKeyFlags.Collision);
                return true;
            case "INTERSECTOBJECTS":
                _intersectObjects.AddRange(SplitNames(value.Length > 255 ? value[..255] : value, trim: true));
                return true;
            case "LINKEDTRIGGERS":
                _linked.AddRange(SplitNames(value.Length > 255 ? value[..255] : value, trim: true));
                return true;
            case "USE_RPGOBJECT":
                _useObject = value;
                return true;
            case "LIGHTID":
                Core.Anim0 = (short)KeyFlags.Number(value);
                if ((Core.Flags & LightSwitch) == 0)
                {
                    Core.Flags |= LightSwitch | LightOn;
                }

                return true;
            case "LIGHTSTATE_INITIAL":
                Core.Flags |= LightSwitch;
                Core.Flags = KeyFlags.Number(value) != 0 ? Core.Flags | LightOn : Core.Flags & ~LightOn;
                return true;
            case "HITPOINTS":
                _hitPoints = _maxHitPoints = KeyFlags.Number(value);
                return true;
            case "MINDAMAGE":
                _minDamage = KeyFlags.Number(value);
                return true;
            case "MAXDAMAGE":
                _maxDamage = KeyFlags.Number(value);
                return true;
            case "AUTOTARGETNAME":
                AutoTargetName = value.ToUpperInvariant();
                return true;
            case "SPECIALDAMAGE":
                _specialDamage = (DamageType)KeyFlags.Parse(value, DamageTypes.Names);
                return true;
            case "WAITSPAWN":
                Flags = KeyFlags.Number(value) != 0 ? Flags | TriggerExtFlags.Waitspawn : Flags & ~TriggerExtFlags.Waitspawn;
                return true;
            case "TARGETS":
                _targets.AddRange(SplitNames(value, trim: false));
                Flags |= TriggerExtFlags.Impulse;
                return true;
            case "IMPULSE":
                _impulse = KeyFlags.Number(value);
                return true;
            case "IMPULSE_DELAYED":
                _impulseDelayed = KeyFlags.Number(value);
                return true;
        }

        if (key.StartsWith("MESSAGE_INSTANT", StringComparison.Ordinal))
        {
            _instant.Add(SimpleMessage.Parse(value, World.NamePrefix));
            return true;
        }

        if (key.StartsWith("MESSAGE_DELAYED", StringComparison.Ordinal))
        {
            _delayed.Add(SimpleMessage.Parse(value, World.NamePrefix));
            return true;
        }

        if (key.StartsWith("MESSAGE_DAMAGED", StringComparison.Ordinal))
        {
            _damaged.Add(SimpleMessage.Parse(value, World.NamePrefix));
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    /// <summary>
    /// Without a delay and without USE it needs no refreshes; a brush becomes its volume (TRIGGER,
    /// turning with it; PROJECTILE hits a destroyable one); USE becomes USE + PLAYER.
    /// </summary>
    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (_delay == 0 && (IntersectNotify & CollisionFlags.Use) == 0)
        {
            Core.Flags |= ObjectFlags.NoRefresh;
        }

        if (_brush >= 0)
        {
            var model = World.Resources.WorldModel(_brush);
            if (World.Files.GetBsp(World.Resources.NameOf(model)) is null)
            {
                World.Log?.Invoke($"(CWObject_Trigger_Ext::OnEvalKey) {this}: Failed to acquire bsp-model.");
            }
            else
            {
                var state = PhysicsState.Default;
                state.SetPrimitive(PrimitiveType.Model, Vector3.Zero, model: model);
                state.Flags = PhysicsFlags.Rotation;
                state.Collision = CollisionFlags.Trigger;
                state.Intersection = (Flags & TriggerExtFlags.Destroyable) != 0 ? CollisionFlags.Projectile : CollisionFlags.None;
                if (!World.Physics.SetPhysics(Index, state))
                {
                    World.Log?.Invoke($"WARNING: {this}: Unable to set trigger physics state.");
                }
            }
        }

        if ((IntersectNotify & CollisionFlags.Use) != 0)
        {
            IntersectNotify = CollisionFlags.Use | CollisionFlags.Player;
        }
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        foreach (var list in (ReadOnlySpan<List<SimpleMessage>>)[_instant, _delayed, _damaged])
        {
            foreach (var message in list)
            {
                message.SendPrecache(World, Index);
            }
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case PhysicsMessages.Intersection:
            case GameMessages.TriggerTouch:
                if (!_busy)
                {
                    Touched(message.Param0);
                }

                return 0;
            case ObjectMessages.Impulse:
                if (!_busy)
                {
                    Fire(message.Sender);
                }

                return 1;
            case GameMessages.WaitSpawn:
                Flags = message.Param0 < 0 ? Flags | TriggerExtFlags.Waitspawn : Flags & ~TriggerExtFlags.Waitspawn;
                return IsAimTarget ? 1 : 0;
            case GameMessages.AutoAimQuery:
                return IsAimTarget ? 1 : 0;
            case GameMessages.LinkedDestroyed:
                if ((Flags & TriggerExtFlags.Destroyable) != 0)
                {
                    World.Destroy(Index);
                }

                return 1;
            case GameMessages.Damage:
                if (IsDestroyable && message.Data is DamageInfo damage)
                {
                    Damage(damage, message.Sender);
                    return 1;
                }

                return 0;
            case GameMessages.RadiusDamage:
                if (IsDestroyable && message.Data is RadiusDamageInfo radiusDamage
                    && EffectArea.Damage(World, Index, radiusDamage, message.Sender) is { } radial)
                {
                    Damage(radial, message.Sender);
                    return 1;
                }

                return 0;
            default:
                return base.OnMessage(message);
        }
    }

    /// <summary>
    /// The delayed part: when the delay runs out, IMPULSE_DELAYED and the delayed messages go with
    /// the stored activator, the light flag flips, and a Once trigger goes.
    /// </summary>
    protected override void OnRefresh()
    {
        if (_counter <= 0)
        {
            return;
        }

        if (--_counter != 0)
        {
            return;
        }

        _busy = true;
        if ((Flags & TriggerExtFlags.ImpulseDelayed) != 0)
        {
            SendImpulse(_impulseDelayed, ResolveActivator());
        }

        if ((Flags & TriggerExtFlags.Random) != 0 && _delayed.Count > 0)
        {
            SendDelayed(_delayed[World.Random(_delayed.Count)]);
        }
        else
        {
            foreach (var message in _delayed)
            {
                SendDelayed(message);
            }
        }

        _busy = false;
        Lead = default;
        Core.Flags ^= LightOn;
        if ((Flags & TriggerExtFlags.Once) != 0)
        {
            World.Destroy(Index);
        }
    }

    /// <summary>
    /// Slot 29: fires unless the delay still runs or it waits for its spawn — IMPULSE to TARGETS, the
    /// instant messages (one random with Random), then the delay starts; a light switch flips; a
    /// Once trigger without a delay goes.
    /// </summary>
    protected virtual void Fire(int activator)
    {
        if (_counter != 0 || (Flags & TriggerExtFlags.Waitspawn) != 0)
        {
            return;
        }

        _busy = true;
        if ((Flags & TriggerExtFlags.Impulse) != 0)
        {
            SendImpulse(_impulse, activator);
        }

        if ((Flags & TriggerExtFlags.Random) != 0)
        {
            if (_instant.Count > 0)
            {
                _instant[World.Random(_instant.Count)].Send(World, Index, activator);
            }
        }
        else
        {
            foreach (var message in _instant)
            {
                message.Send(World, Index, activator);
            }
        }

        _counter = _delay;
        _busy = false;
        _activator = activator == 0 ? new ObjectReference(0, 0) : World.Reference(activator);
        Lead = _counter > 0 ? new(World.PlayerOfObject(activator)) : default;
        if ((Core.Flags & LightSwitch) != 0)
        {
            Core.Flags ^= LightOn;
        }

        if (_counter == 0 && (Flags & TriggerExtFlags.Once) != 0)
        {
            World.Destroy(Index);
        }
    }

    // ReviewV5 #252 (W5-1): the original sends 0 with no activator (1006E760 turns it into
    // player 0); a stored reference that went stale still resolves to -1 and stays a no-op.
    private int ResolveActivator() => _activator.Index == 0 ? 0 : World.Resolve(_activator);

    // Its harm is for the player who set it off: if he left, it is not for the one who stayed
    // (docs/decisions.md, 66).
    private void SendDelayed(SimpleMessage message)
    {
        if (!Lead.IsGone(World) || !ScriptLead.Harms(message)) { message.Send(World, Index, ResolveActivator()); }
    }

    private bool IsDestroyable => (Flags & (TriggerExtFlags.Destroyable | TriggerExtFlags.Waitspawn)) == TriggerExtFlags.Destroyable;

    private bool IsAimTarget => IsDestroyable && AutoTargetName.Length > 0;

    // Names split at ',', ';' and ' ', as object names; empty ones stay and never match.
    private IEnumerable<string> SplitNames(string value, bool trim) =>
        value.Split([',', ';', ' ']).Select(name => World.Name(trim ? name.Trim() : name));

    // Slot 28: the impulse to every TARGETS name in order.
    private void SendImpulse(int value, int activator)
    {
        foreach (var target in _targets)
        {
            World.Send(target, new ObjectMessage(ObjectMessages.Impulse, value, 0, activator));
        }
    }

    // A notification: only named objects when INTERSECTOBJECTS lists any; a USE trigger offers
    // itself to the character instead of firing.
    private void Touched(int index)
    {
        if (_intersectObjects.Count > 0)
        {
            if (World[index]?.Name is { } name && _intersectObjects.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                Fire(index);
            }

            return;
        }

        if ((Flags & TriggerExtFlags.Waitspawn) == 0 && (IntersectNotify & CollisionFlags.Use) != 0)
        {
            World.Send(index, new ObjectMessage(GameMessages.UseHint, 0, 0, Index, Data: _useObject));
            return;
        }

        Fire(index);
    }

    // Damage (1006CF30): SPECIALDAMAGE filters the types, MINDAMAGE the amount; MAXDAMAGE caps it by
    // MAXDAMAGETYPE; MESSAGE_DAMAGED goes for every hit; at no hit points it fires, tells the
    // LINKEDTRIGGERS and goes.
    private void Damage(DamageInfo damage, int attacker)
    {
        int amount = damage.Amount;
        if ((_specialDamage != 0 && (damage.Type & _specialDamage) == 0) || amount <= _minDamage)
        {
            return;
        }

        var damagedSent = false;
        if (_maxDamage != -1 && amount > _maxDamage)
        {
            switch (_maxDamageType)
            {
                case 0:
                    amount = _maxDamage;
                    break;
                case 1:
                    var times = Math.Min(amount / _maxDamage, _hitPoints / _maxDamage);
                    if (amount % _maxDamage >= _minDamage)
                    {
                        times++;
                    }
                    else
                    {
                        amount -= amount % _maxDamage;
                    }

                    for (var i = 0; i < times; i++)
                    {
                        SendDamaged(attacker);
                    }

                    damagedSent = true;
                    break;
                case 2:
                    _hitPoints = amount;
                    break;
                case 3:
                    World.Destroy(Index);
                    return;
            }
        }

        if (amount <= 0)
        {
            return;
        }

        if (!damagedSent)
        {
            SendDamaged(attacker);
        }

        // HITPOINTS 0 goes at the first hit; negative hit points never go.
        if (_hitPoints > 0)
        {
            _hitPoints = Math.Max(_hitPoints - amount, 0);
            Core.Anim1 = (short)(_maxHitPoints == 0 ? 255 : 255 - (255 * _hitPoints / _maxHitPoints));
        }

        if (_hitPoints != 0)
        {
            return;
        }

        Fire(attacker);
        foreach (var linked in _linked)
        {
            World.Send(linked, new ObjectMessage(GameMessages.LinkedDestroyed, 0, 0, Index));
        }

        World.Destroy(Index);
    }

    private void SendDamaged(int attacker)
    {
        foreach (var message in _damaged)
        {
            message.Send(World, Index, attacker);
        }
    }
}

/// <summary>
/// <c>trigger_waterjump</c> (GameClasses.dll 1006EBF0, 1006EC60): a USE trigger that throws the
/// character who uses it out of the water, 10 forward and 20 up in the character's heading. A
/// character then starts the jump of its weapon's group, base + 9 (10137BE0), as a jump from the
/// ground does.
/// </summary>
public sealed class TriggerWaterJumpObject : TriggerExtObject
{
    private const float Forward = 10;
    private const float Up = 20;

    public TriggerWaterJumpObject()
    {
        IntersectNotify = CollisionFlags.Use;
    }

    protected override void Fire(int activator)
    {
        if (World[activator] is null)
        {
            return;
        }

        var heading = World.WorldMatrix(activator);
        var forward = new Vector3(heading.M11, heading.M12, 0);
        forward = forward.LengthSquared() > 0 ? Vector3.Normalize(forward) : Vector3.UnitX;
        World.Physics.SetVelocity(activator, (forward * Forward) + (Vector3.UnitZ * Up));
        if (World[activator] is CharacterObject character)
        {
            CharacterStep.Replace(character.State.Clock, ref character.State, CharacterStep.WeaponBaseOf(character.Core) + CharacterAnimations.Jump);
        }
    }
}
