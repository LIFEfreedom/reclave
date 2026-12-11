using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>
/// <c>trigger</c> and the base of its family (CWObject_Trigger, GameClasses.dll 1002E560, 1002A470,
/// 10027700, 100294A0, 10029550; analysis/gameplay/objects.md §trigger): a volume that tells its
/// TARGET, with the impulse MODE, whoever the physics reports in it (0x03 for objects whose
/// OBJECT_FLAGS meet TRIGGEROBJECTS, CHARACTER by default). ACTIVE makes it look every tick itself.
/// The volume is a brush of the world (BSPMODELINDEX) or a model (MODEL, PHYSMODEL). Triggers never
/// go to clients (NOUPDATE).
/// </summary>
public class TriggerObject : ServerObject
{
    public TriggerObject()
    {
        Core.Flags = ObjectFlags.NoUpdate;
        IntersectNotify = CollisionFlags.Character;
    }

    /// <summary>TRIGGEROBJECTS (+484): whom ACTIVE polling looks for; the key sets INTERSECTNOTIFY too.</summary>
    public CollisionFlags TriggerObjects { get; set; } = CollisionFlags.Character;

    /// <summary>MODE (+488): the impulse's value.</summary>
    public int Mode { get; set; }

    /// <summary>ACTIVE (+492): poll every tick instead of waiting for notifications only.</summary>
    public short Active { get; set; }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write((uint)TriggerObjects); writer.Write(Mode); writer.Write(Active);
        writer.Write((uint)VolumeCollision); writer.Write((uint)VolumeIntersection);
    }

    /// <summary>OBJECT_FLAGS of the volume (+496): TRIGGER.</summary>
    protected CollisionFlags VolumeCollision { get; set; } = CollisionFlags.Trigger;

    /// <summary>INTERSECTIONFLAGS of a brush volume (+500): none, PROJECTILE for trigger_destroy.</summary>
    protected CollisionFlags VolumeIntersection { get; set; }

    /// <summary>Slot 28: sets the trigger off; the base sends TARGET the impulse MODE with the activator as sender.</summary>
    protected virtual void Trigger(int activator)
    {
        if (!string.IsNullOrEmpty(Target))
        {
            World.Send(Target, new ObjectMessage(ObjectMessages.Impulse, Mode, 0, activator));
        }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value;
        switch (key)
        {
            case "BSPMODELINDEX":
                SetBrushVolume(KeyFlags.Number(value));
                return true;
            case "MODEL":
            case "PHYSMODEL":
                SetModelVolume(value.Trim());
                return base.OnEvalKey(key, node);
            case "TRIGGEROBJECTS":
                TriggerObjects = (CollisionFlags)KeyFlags.Parse(value, PhysicsKeyFlags.Collision);
                IntersectNotify = TriggerObjects;
                return true;
            case "MODE":
                Mode = KeyFlags.Number(value);
                return true;
            case "ACTIVE":
                Active = (short)KeyFlags.Number(value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code is PhysicsMessages.Intersection or GameMessages.TriggerTouch)
        {
            Trigger(message.Param0);
            return 0;
        }

        return base.OnMessage(message);
    }

    /// <summary>
    /// Without ACTIVE the first refresh switches refreshes off (NOREFRESH); with it, every object that
    /// TRIGGEROBJECTS takes and whose primitive touches the volume gets the trigger a 0x300.
    /// </summary>
    protected override void OnRefresh()
    {
        if (Active == 0)
        {
            Core.Flags |= ObjectFlags.NoRefresh;
            return;
        }

        PollOccupants();
    }

    /// <summary>Every object that TRIGGEROBJECTS takes and whose primitive touches the volume gets the trigger a 0x300.</summary>
    protected void PollOccupants()
    {
        var state = Core.Physics with { Intersection = TriggerObjects };
        var selection = World.Physics.PushEmptySelection();
        List<int> found;
        try
        {
            World.Physics.SelectIntersecting(selection, World.WorldMatrix(Index), state);
            found = [.. World.Physics.GetSelection(selection)];
        }
        finally
        {
            World.Physics.PopSelection();
        }

        foreach (var index in found)
        {
            World.Send(Index, new ObjectMessage(GameMessages.TriggerTouch, index));
        }
    }

    /// <summary>The message handling of the plain object, past the trigger's.</summary>
    protected int PlainMessage(in ObjectMessage message) => base.OnMessage(message);

    /// <summary>A world brush as the volume (1002A470): MODEL of <c>$WORLD:n</c>, turning with the object.</summary>
    protected void SetBrushVolume(int index)
    {
        var model = World.Resources.WorldModel(index);
        if (World.Files.GetBsp(World.Resources.NameOf(model)) is null)
        {
            World.Log?.Invoke($"(CWObject_Trigger::OnEvalKey) {this}: Failed to acquire world-model.");
            return;
        }

        if (Core.Model0 == 0)
        {
            Core.Model0 = (ushort)model;
        }

        var state = PhysicsState.Default;
        state.SetPrimitive(PrimitiveType.Model, Vector3.Zero, model: model);
        state.Flags = PhysicsFlags.Rotation;
        state.Collision = VolumeCollision;
        state.Intersection = VolumeIntersection;
        if (!World.Physics.SetPhysics(Index, state))
        {
            World.Log?.Invoke($"WARNING: {this}: Unable to set trigger physics state.");
        }
    }

    // A model as the volume (Model_SetPhys, inlined in 1002A470): it must be a physics model; the
    // state keeps its INTERSECTIONFLAGS, no ROTATION.
    private void SetModelVolume(string name)
    {
        var model = name.Length > 0 ? World.Resources.Model(name) : 0;
        if (model == 0 || World.Resources.ClassOf(model) != ResourceClass.Bsp || World.Files.GetBsp(World.Resources.NameOf(model)) is null)
        {
            World.Log?.Invoke($"(CWObject_Trigger::OnEvalKey) {this}: Model was not a physics-model.");
            return;
        }

        var state = Core.Physics;
        state.SetPrimitive(PrimitiveType.Model, Vector3.Zero, model: model);
        state.Flags = PhysicsFlags.None;
        state.Collision = VolumeCollision;
        World.Physics.SetPhysics(Index, state);
    }
}

/// <summary>
/// <c>trigger_message</c> (GameClasses.dll 1006BA20, 1006B3E0): on a notification prints MESSAGE to
/// the console and sets off TARGET, then sleeps WAIT seconds' worth of notifications; WAIT 0 fires
/// once and removes the trigger. Polling (0x300) sets off TARGET without the text or the count.
/// </summary>
public sealed class TriggerMessageObject : TriggerObject
{
    private string? _text;
    private int _wait;
    private int _skip;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_skip);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "MESSAGE":
                _text = node.Value;
                return true;
            case "WAIT":
                _wait = KeyFlags.Ticks(node.Value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code != PhysicsMessages.Intersection)
        {
            return base.OnMessage(message);
        }

        if (_skip > 0)
        {
            _skip--;
            return 0;
        }

        if (!string.IsNullOrEmpty(_text))
        {
            World.Log?.Invoke(_text);
        }

        Trigger(message.Sender);
        _skip = _wait;
        if (_wait == 0)
        {
            World.Destroy(Index);
        }

        return 0;
    }
}

/// <summary>
/// <c>trigger_destroy</c> (GameClasses.dll 1006BA90, 1006B8D0, 1006B7A0): a volume projectiles hit;
/// damage over MINDAMAGE takes HITPOINTS (100) down, and at none it sets off TARGET and every
/// namesake — a namesake removes itself on the impulse without firing its own TARGET, and so does
/// this one. An unnamed one stays and fires on every further hit.
/// </summary>
public sealed class TriggerDestroyObject : TriggerObject
{
    private int _hitPoints = 100;
    private int _minDamage;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_hitPoints);
    }

    public int HitPoints => _hitPoints;

    public TriggerDestroyObject()
    {
        TriggerObjects = CollisionFlags.None;
        IntersectNotify = CollisionFlags.None;
        VolumeIntersection = CollisionFlags.Projectile;
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "HITPOINTS":
                _hitPoints = KeyFlags.Number(node.Value);
                return true;
            case "MINDAMAGE":
                _minDamage = KeyFlags.Number(node.Value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case GameMessages.Damage:
                if (message.Data is not DamageInfo damage)
                {
                    return 0;
                }

                if (damage.Amount > _minDamage)
                {
                    _hitPoints -= damage.Amount;
                    if (_hitPoints <= 0)
                    {
                        Destroyed();
                    }
                }

                return 1;
            case GameMessages.RadiusDamage:
                if (message.Data is RadiusDamageInfo radiusDamage
                    && EffectArea.Damage(World, Index, radiusDamage, message.Sender) is { } radial)
                {
                    return OnMessage(new ObjectMessage(GameMessages.Damage, Sender: message.Sender, Data: radial));
                }

                return 0;
            case ObjectMessages.Impulse:
                World.Destroy(Index);
                return 0;
            default:
                return base.OnMessage(message);
        }
    }

    // Slot 29: the impulse to TARGET, then to its own name.
    private void Destroyed()
    {
        var impulse = new ObjectMessage(ObjectMessages.Impulse, Mode, 0, -1);
        if (!string.IsNullOrEmpty(Target))
        {
            World.Send(Target, impulse);
        }

        if (Name is not null)
        {
            World.Send(Name, impulse);
        }
    }
}

/// <summary>
/// <c>trigger_damage</c> (GameClasses.dll 1006BAE0, 1006B580, 1006B6C0): damages whoever is reported
/// in it, DAMAGE per hit at HITSPERSECOND — on ticks divisible by the interval, each object once a
/// tick (the original: one object a tick, so of two players in a fire one was never hurt);
/// HITSPERSECOND −1 hits every notification with 1 000 000, which the 16-bit amount makes 16 960.
/// </summary>
public sealed class TriggerDamageObject : TriggerObject
{
    // (Р15) The original hurts only on intersection notifications, and a placement blocked by the
    // BSP centre fallback (a PhysSolid leaf with no face on it — the clip bottom under the lava
    // of Kam-Zara) lets none out: whoever fell in was hurt only while falling, then stood in the
    // volume unharmed and could not climb out. DAMAGE is per second, so the volume polls its
    // occupants like an ACTIVE trigger does; the mark of the tick and of whom it hurt keeps it to
    // one hit a tick for each.
    protected override void OnRefresh() => PollOccupants();

    private short _damage = 20;
    private short _interval = 1;
    private short _type = (short)DamageType.Fire;
    private short _lastTick;
    private readonly List<int> _hurt = [];

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer); writer.Write(_lastTick);
        writer.Write(_hurt.Count);
        foreach (var index in _hurt) { writer.Write(index); }
    }

    public TriggerDamageObject()
    {
        TriggerObjects = CollisionFlags.Pickup | CollisionFlags.Character;
        IntersectNotify = TriggerObjects;
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "DAMAGE":
                _damage = (short)KeyFlags.Number(node.Value);
                return true;
            case "DAMAGETYPE":
                _type = (short)KeyFlags.Number(node.Value);
                return true;
            case "HITSPERSECOND":
                var hits = KeyFlags.Number(node.Value);
                _interval = hits == -1 ? (short)-1 : hits == 0 ? (short)0 : (short)(int)(20.0 / hits);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code is not (PhysicsMessages.Intersection or GameMessages.TriggerTouch))
        {
            return PlainMessage(message);
        }

        var tick = World.Tick;
        double amount;
        if (_interval == -1)
        {
            amount = 1_000_000.0;
        }
        else if (_interval == 0)
        {
            // The engine divides by zero here (HITSPERSECOND 0 or above 20); the remake never hits.
            return 0;
        }
        else
        {
            // The mark is 16 bits wide and the tick is not: past tick 32767 they compare only
            // as 16-bit values, or the mark never matches and every report hits.
            if (tick % _interval != 0)
            {
                return 0;
            }

            if (unchecked((short)tick) != _lastTick)
            {
                _hurt.Clear();
                _lastTick = unchecked((short)tick);
            }

            if (_hurt.Contains(message.Param0))
            {
                return 0;
            }

            _hurt.Add(message.Param0);
            amount = _interval * _damage * 0.05;
        }

        var damage = new DamageInfo(unchecked((ushort)(int)amount), (DamageType)_type);
        World.Send(message.Param0, new ObjectMessage(GameMessages.Damage, 0, 0, Index, Data: damage));
        return 0;
    }
}

/// <summary>
/// <c>trigger_teleport</c> (GameClasses.dll 10030600, 1002AA70, 100296D0): an object whose primitive
/// touches the volume goes to a random object named TARGET (info_teleport_destination), keeping its
/// place and turn relative to the trigger; one standing there is crushed (0x106). Without
/// TELEPORT_SILENT it flashes and sounds. Remake (decisions.md 61): a player is put beside a partner
/// who still stands at the exit, and crushes nobody.
/// </summary>
public sealed class TriggerTeleportObject : TriggerObject
{
    private bool _silent;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "TELEPORT_SILENT")
        {
            _silent = true;
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (!_silent)
        {
            Core.Sound0 = (ushort)World.SoundNumber("TELEPORT3");
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code is not (PhysicsMessages.Intersection or GameMessages.TriggerTouch))
        {
            return PlainMessage(message);
        }

        Teleport(message.Param0);
        return 0;
    }

    private void Teleport(int index)
    {
        if (World[index] is null || !World.Physics.Touches(index, Index))
        {
            return;
        }

        var destinations = World.FindAll(Target ?? "");
        if (destinations.Count == 0)
        {
            return;
        }

        var destination = destinations[World.Random(destinations.Count)];
        var from = World.WorldMatrix(index);
        if (!_silent)
        {
            World.Create("Explosion2", Matrix4x4.CreateTranslation(from.Translation));
            World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber("TELEPORT1"));
        }

        var to = World.WorldMatrix(destination.Index);
        var matrix = from * PhysicsWorld.RigidInverse(World.WorldMatrix(Index)) * to;
        if (!Place(index, matrix))
        {
            matrix.M43 += 1;
            if (!Place(index, matrix))
            {
                World.Log?.Invoke($"WARNING: Unable to teleport {index} to {matrix.Translation}.");
                var standing = to;
                standing.M43 += 1;
                if (!Place(index, standing))
                {
                    World.Log?.Invoke($"WARNING: Unable to teleport {index} to {standing.Translation}.");
                }
            }
        }

        if (!_silent)
        {
            World.PlaySound(World.WorldMatrix(index).Translation, World.SoundNumber("TELEPORT2"));
        }
    }

    // Puts the object down (100296D0): where it does not fit, whatever is there is crushed and the
    // place tried once more; the object hears 0x211 when it stands.
    private bool Place(int index, in Matrix4x4 matrix)
    {
        if (World[index] is not { } obj)
        {
            return true;
        }

        if (!World.Physics.Place(index, matrix))
        {
            var selection = World.Physics.PushEmptySelection();
            List<int> crushed;
            try
            {
                World.Physics.SelectIntersecting(selection, matrix, obj.Core.Physics);
                crushed = [.. World.Physics.GetSelection(selection)];
            }
            finally
            {
                World.Physics.PopSelection();
            }

            if (PartnerAmong(index, crushed) is { } partner)
            {
                // The partner's own place is known to hold a character, the exit's offset is not.
                ((CharacterObject)obj).MoveBeside(partner);
                return true;
            }

            foreach (var victim in crushed)
            {
                World.Send(victim, new ObjectMessage(GameMessages.Telefrag, 0, 0, index));
            }

            if (!World.Physics.Place(index, matrix))
            {
                return false;
            }
        }

        World.Send(index, new ObjectMessage(GameMessages.Teleported));
        return true;
    }

    // Two living players of one side: the campaign's coop. In the network modes every player is of
    // team −4, an enemy of all (decisions.md 41), and the exit still crushes.
    private int? PartnerAmong(int index, List<int> standing)
    {
        if (World[index] is not CharacterObject { Team: >= 0 } traveller || World.PlayerOfObject(index) is null) { return null; }
        foreach (var other in standing)
        {
            if (other != index && World[other] is CharacterObject { IsDead: false } partner && partner.Team == traveller.Team
                && World.PlayerOfObject(other) is not null) { return other; }
        }

        return null;
    }
}

/// <summary>
/// <c>trigger_accpad</c> (GameClasses.dll 10065000, 10063C50, 10063100, 10063170): sets the velocity
/// of whoever it reports to VELOCITY (units per tick, 0 0 32 by default), then rests four ticks.
/// </summary>
public sealed class TriggerAccPadObject : TriggerObject
{
    private Vector3 _velocity = new(0, 0, 32);
    private int _rest;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_rest);
    }

    public TriggerAccPadObject()
    {
        TriggerObjects = CollisionFlags.PhysObject | CollisionFlags.Character;
        IntersectNotify = TriggerObjects;
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "VELOCITY")
        {
            _velocity = ObjectPlacement.ParseVector(node.Value);
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code is not (PhysicsMessages.Intersection or GameMessages.TriggerTouch))
        {
            return base.OnMessage(message);
        }

        if (_rest == 0)
        {
            World.Physics.SetVelocity(message.Param0, _velocity);
            _rest = 4;
            Core.Flags &= ~ObjectFlags.NoRefresh;
        }

        return 0;
    }

    protected override void OnRefresh()
    {
        if (_rest > 0)
        {
            _rest--;
        }

        base.OnRefresh();
        if (_rest != 0)
        {
            Core.Flags &= ~ObjectFlags.NoRefresh;
        }
    }
}

/// <summary>
/// <c>fleezone</c> and <c>darkzone</c> (GameClasses.dll 1006E350, 1006E410): tell a player that came
/// in (0x103B, 0x103C).
/// </summary>
public sealed class ZoneObject : TriggerObject
{
    private readonly int _code;
    private readonly HashSet<ObjectReference> _loggedExits = [];

    public ZoneObject(int code)
    {
        _code = code;
        TriggerObjects = CollisionFlags.Player;
        IntersectNotify = TriggerObjects;
    }

    protected override void Trigger(int activator)
    {
        if (_code == GameMessages.FleeZone && World[activator] is not null && _loggedExits.Add(World.Reference(activator)))
        {
            World.Log?.Invoke($"Выход уровня {World.WorldName}: fleezone={Index}/{Name}, игрок={activator}, такт={World.Tick}.");
        }
        World.Send(activator, new ObjectMessage(_code));
    }
}

/// <summary>
/// <c>trigger_aidie</c> (GameClasses.dll 1006BF00, 1006C160, 1006C2A0, 1006BFC0): keeps the
/// characters (not players) seen in it during the last second, sets their velocity to VELOCITY and,
/// once they have been in longer than ACTIVATIONDELAY, suffocates them with 10 000 every tick.
/// </summary>
public sealed class TriggerAiDieObject : TriggerObject
{
    private readonly List<(ObjectReference Target, int First, int Last)> _seen = [];
    private Vector3 _velocity;
    private int _delay = 40;

    public TriggerAiDieObject()
    {
        TriggerObjects = CollisionFlags.Character;
        IntersectNotify = TriggerObjects;
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "VELOCITY":
                _velocity = ObjectPlacement.ParseVector(node.Value) * 0.050000001f;
                return true;
            case "ACTIVATIONDELAY":
                _delay = KeyFlags.Ticks(node.Value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void Trigger(int activator)
    {
        if (World[activator] is not { } obj || (obj.Core.Collision & CollisionFlags.Player) != 0)
        {
            return;
        }

        var reference = World.Reference(activator);
        var now = World.Tick;
        var at = _seen.FindIndex(entry => entry.Target == reference);
        if (at >= 0)
        {
            _seen[at] = _seen[at] with { Last = now };
        }
        else
        {
            _seen.Add((reference, now, now));
        }
    }

    // GC:1006BFC0 does not look at ACTIVE (+492): no trigger_aidie in the data has the key, the
    // list fills from INTERSECTNOTIFY alone. FIRST (+4 of the entry) is never rewritten, so
    // ACTIVATIONDELAY counts from the first tick of the stay.
    protected override void OnRefresh()
    {
        var now = World.Tick;
        for (var i = _seen.Count - 1; i >= 0; i--)
        {
            var target = World.Resolve(_seen[i].Target);
            if (target < 0)
            {
                _seen.RemoveAt(i);
                continue;
            }

            var (_, first, last) = _seen[i];
            // ReviewV3 W-7: staleness first — an entry outlives neither death nor possession:
            // a target that became a player is dropped like any stale one, so ACTIVATIONDELAY
            // restarts when it stops being a player.
            if (last < now - 20)
            {
                _seen.RemoveAt(i);
            }
            else if (World[target] is not { } seen || (seen.Core.Collision & CollisionFlags.Player) != 0)
            {
                continue;
            }
            else
            {
                if (_velocity != Vector3.Zero)
                {
                    World.Physics.SetVelocity(target, _velocity);
                }

                if (now - first > _delay)
                {
                    World.Send(target, new ObjectMessage(GameMessages.Damage, 0, 0, Index, Data: new DamageInfo(10000, DamageType.Suffocate)));
                }
            }
        }
    }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_velocity.X); writer.Write(_velocity.Y); writer.Write(_velocity.Z); writer.Write(_delay);
        writer.Write(_seen.Count);
        foreach (var (target, first, last) in _seen)
        {
            writer.Write(target.Index); writer.Write(target.Generation); writer.Write(first); writer.Write(last);
        }
    }
}
