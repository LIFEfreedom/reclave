using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

[Flags]
public enum SiegeFlags
{
    None = 0,
    AcceleratedRelease = 0x1,
    ControlledCharge = 0x2,
    LockPlayer = 0x4,
    AutoCharge = 0x8,
}

/// <summary>A rider-controlled hook which charges and fires a named emitter.</summary>
public sealed class SiegeObject : HookObject
{
    private const int ChargeMessages = 0;
    private const int ReleaseMessages = 2;
    private const int FireMessages = 3;
    private const int MountMessages = 4;
    private const int UnmountMessages = 5;
    private const int SpawnMessages = 6;

    private static readonly ImmutableArray<string> FlagNames =
        ["accelleratedrelease", "controlledcharge", "lockplayer", "autocharge"];

    private string? _cameraName;
    private string? _emitterName;
    private readonly List<string> _engineNames = [];
    private SiegeFlags _flags;
    private float _limitX = 0.25f;
    private float _limitY = 0.25f;
    private int _chargeDuration = 20;
    private int _releaseDuration = 1;
    private int _reloadDuration = 20;
    private float _minimumVelocity = -1;
    private float _maximumVelocity = -1;
    private readonly SimpleMessageContainer _messages = new();
    private ObjectReference _rider = ObjectReference.None;
    private int _camera = -1;
    private int _emitter = -1;
    private int _phaseTick;
    private ControlButtons _buttons;

    public SiegeObject()
    {
        Kind = AttachKind.Siege;
        State.SiegeLimitX = _limitX;
        State.SiegeLimitY = _limitY;
        State.SiegeChargeDuration = _chargeDuration;
        State.SiegeReleaseDuration = _releaseDuration;
        _messages.Register(ChargeMessages, "MSG_CHARGE");
        _messages.Register(ReleaseMessages, "MSG_RELEASE");
        _messages.Register(FireMessages, "MSG_FIRE");
        _messages.Register(MountMessages, "MSG_MOUNT");
        _messages.Register(UnmountMessages, "MSG_UNMOUNT");
        _messages.Register(SpawnMessages, "MSG_SPAWN");
    }

    public int Rider => World.Resolve(_rider);

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_rider.Index); writer.Write(_rider.Generation); writer.Write(_camera); writer.Write(_emitter);
        writer.Write(_phaseTick); writer.Write((int)_buttons); writer.Write((int)_flags);
    }

    public int Emitter => _emitter;

    protected override void ClientNeeds(List<int> objects)
    {
        base.ClientNeeds(objects);
        if (State.SiegeCamera > 0)
        {
            objects.Add(State.SiegeCamera);
        }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "CAMERA": _cameraName = World.Name(value); return true;
            case "EMITTER": _emitterName = World.Name(value); return true;
            case "ENGINES":
                _engineNames.AddRange(value
                    .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(World.Name));
                return true;
            case "SIEGEFLAGS":
                _flags = (SiegeFlags)KeyFlags.Parse(value, FlagNames);
                State.SiegeAcceleratedRelease = _flags.HasFlag(SiegeFlags.AcceleratedRelease) ? (byte)1 : (byte)0;
                return true;
            case "LIMITX": State.SiegeLimitX = _limitX = MathF.Abs(ObjectPlacement.ParseFloat(value) / 360); return true;
            case "LIMITY": State.SiegeLimitY = _limitY = MathF.Abs(ObjectPlacement.ParseFloat(value) / 360); return true;
            case "CHARGEDURATION":
                State.SiegeChargeDuration = _chargeDuration = KeyFlags.Ticks(value);
                return true;
            case "RELEASEDURATION":
                State.SiegeReleaseDuration = _releaseDuration = KeyFlags.Ticks(value);
                return true;
            case "RELOADDURATION": _reloadDuration = KeyFlags.Ticks(value); return true;
            case "MINEMITTERVELOCITY": _minimumVelocity = ObjectPlacement.ParseFloat(value); return true;
            case "MAXEMITTERVELOCITY": _maximumVelocity = ObjectPlacement.ParseFloat(value); return true;
            default: return _messages.Parse(key, value, World.NamePrefix) || base.OnEvalKey(key, node);
        }
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        _camera = Resolve(_cameraName);
        State.SiegeCamera = (ushort)Math.Max(_camera, 0);
        _emitter = Resolve(_emitterName);
        foreach (var name in _engineNames)
        {
            if (Resolve(name) is var engine and >= 0)
            {
                World.Send(engine, new ObjectMessage(GameMessages.SetTimeOwner, Index));
            }
        }

        _messages.SendPrecache(World, Index);
        Send(SpawnMessages, -1);
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            // GC:1005D130: триггер адресует 0x100F машине, активатор приходит в P1.
            case GameMessages.Mount:
                return message.Param1 > 0
                    ? World.Send(message.Param1, new ObjectMessage(GameMessages.Mount, Index, Sender: Index)) : 0;
            case GameMessages.SiegeMounted:
                return Mount(message.Sender);
            case GameMessages.SiegeUnmounted when message.Sender == Rider:
                Unmount(notifyRider: false);
                return 1;
            case GameMessages.SiegeControl when message.Sender == Rider && message.Data is ControlRecord record:
                Control(record);
                return 1;
            case GameMessages.OwnerTime when message.Data is PathQuery query:
                query.Time = State.SiegeEngineTime(query.Time);
                return 1;
            case ObjectMessages.GetWorldMatrix when _camera >= 0 && _camera != Index:
                return World.Send(_camera, message);
            default:
                return base.OnMessage(message);
        }
    }

    protected override void OnRefresh()
    {
        base.OnRefresh();
        var rider = Rider;
        if (rider < 0 || World.Send(rider, new ObjectMessage(GameMessages.IsDead)) != 0)
        {
            if (_rider != ObjectReference.None)
            {
                Unmount(notifyRider: rider >= 0);
            }

            Center();
        }

        // GC:1005C620: the charge, the release and the reload go on without a rider too.
        switch (State.SiegePhase)
        {
            case 1:
                State.SiegeCharge = _chargeDuration <= 0 ? 1
                    : Math.Clamp((World.Tick - _phaseTick) / (float)_chargeDuration, 0, 1);
                if (State.SiegeCharge >= 1 && ((_buttons & ControlButtons.Attack) != 0
                    || (_flags & (SiegeFlags.ControlledCharge | SiegeFlags.AutoCharge)) == 0))
                {
                    BeginRelease();
                }

                break;
            case 2:
                var duration = Math.Max(1, _releaseDuration);
                State.SiegeCharge = State.SiegeEngineTime(World.Tick);
                if (World.Tick - _phaseTick >= duration)
                {
                    Fire(State.SiegeReleaseCharge);
                    State.SiegePhase = 3;
                    State.SiegeCharge = 0;
                    _phaseTick = World.Tick;
                    State.SiegePhaseTick = _phaseTick;
                }

                break;
            case 3 when World.Tick - _phaseTick >= _reloadDuration:
                State.SiegePhase = 0;
                State.SiegeCharge = 0;
                if (_flags.HasFlag(SiegeFlags.AutoCharge) || (_buttons & ControlButtons.Attack) != 0)
                {
                    BeginCharge();
                }

                break;
        }
    }

    protected override void OnDestroy()
    {
        State.SiegePhase = 0;
        Unmount(notifyRider: true);
        base.OnDestroy();
    }

    private int Mount(int rider)
    {
        if (rider <= 0 || World[rider] is not CharacterObject { IsDead: false }
            || Rider is var current && current >= 0 && current != rider)
        {
            return 0;
        }

        _rider = World.Reference(rider);
        State.SiegeRider = (ushort)rider;
        Send(MountMessages, rider);
        if (_flags.HasFlag(SiegeFlags.AutoCharge) && State.SiegePhase == 0)
        {
            BeginCharge();
        }

        return 1;
    }

    private void Unmount(bool notifyRider)
    {
        // GC:1005D050: with the rider a controlled charge is let go.
        if (State.SiegePhase == 1 && _flags.HasFlag(SiegeFlags.ControlledCharge)) { BeginRelease(); }

        var rider = Rider;
        _rider = ObjectReference.None;
        State.SiegeRider = 0;
        _buttons = ControlButtons.None;
        if (rider >= 0)
        {
            Send(UnmountMessages, rider);
            if (notifyRider)
            {
                World.Send(rider, new ObjectMessage(GameMessages.SiegeUnmounted, Sender: Index));
            }
        }
    }

    private void Control(in ControlRecord record)
    {
        if (record.Type == ControlType.Look && record.Size == 6)
        {
            var look = record.Int16Vector;
            State.SiegePitch = Math.Clamp(State.SiegePitch + (look.Y * 0.5f / 65536), -_limitY, _limitY);
            State.SiegeYaw = Math.Clamp(State.SiegeYaw + (look.Z * 0.5f / 65536), -_limitX, _limitX);
            Cache.Reset();
            World.Physics.PlaceInWorld(Index, CurrentMatrix);
            return;
        }

        if (record.Type != ControlType.Buttons || record.Size != 4)
        {
            return;
        }

        var buttons = (ControlButtons)record.UInt32(0);
        if ((buttons & ControlButtons.Attack2) != 0 && (_buttons & ControlButtons.Attack2) == 0
            && !_flags.HasFlag(SiegeFlags.LockPlayer))
        {
            Unmount(notifyRider: true);
            return;
        }

        var attack = (buttons & ControlButtons.Attack) != 0;
        var previous = (_buttons & ControlButtons.Attack) != 0;
        if (attack && State.SiegePhase == 0)
        {
            BeginCharge();
        }
        if (State.SiegePhase == 1 && (attack && State.SiegeCharge >= 1
            || !attack && previous && _flags.HasFlag(SiegeFlags.ControlledCharge)))
        {
            BeginRelease();
        }

        _buttons = buttons;
    }

    private void Center()
    {
        var yaw = TowardsZero(State.SiegeYaw);
        var pitch = TowardsZero(State.SiegePitch);
        if (yaw == State.SiegeYaw && pitch == State.SiegePitch)
        {
            return;
        }

        State.SiegeYaw = yaw;
        State.SiegePitch = pitch;
        Cache.Reset();
        World.Physics.PlaceInWorld(Index, CurrentMatrix);
    }

    private static float TowardsZero(float value) => value > 0
        ? MathF.Max(0, value - 0.01f)
        : MathF.Min(0, value + 0.01f);

    private void BeginCharge()
    {
        State.SiegePhase = 1;
        State.SiegeCharge = _chargeDuration <= 0 ? 1 : 0;
        _phaseTick = World.Tick;
        State.SiegePhaseTick = _phaseTick;
        Send(ChargeMessages, Rider);
    }

    private void BeginRelease()
    {
        State.SiegePhase = 2;
        State.SiegeReleaseCharge = State.SiegeCharge;
        _phaseTick = World.Tick;
        State.SiegePhaseTick = _phaseTick;
        Send(ReleaseMessages, Rider);
    }

    private void Fire(float charge)
    {
        // GC:1005CD80: the scenario scripts run before the shot, and the impulse (or 0x5004)
        // goes to every object named EMITTER at the moment of the shot - never to a slot index
        // stored when the world spawned.
        Send(FireMessages, Rider);
        _emitter = -1;
        if (string.IsNullOrEmpty(_emitterName))
        {
            return;
        }

        foreach (var emitter in World.FindAll(_emitterName).ToList())
        {
            _emitter = emitter.Index;
            // GC:1005CD80: -1 means an impulse with the own VELOCITY of the emitter.
            if (_minimumVelocity == -1)
            {
                World.Send(emitter.Index, new ObjectMessage(ObjectMessages.Impulse, Sender: Rider));
            }
            else
            {
                var velocity = _minimumVelocity + ((_maximumVelocity - _minimumVelocity) * charge);
                World.Send(emitter.Index, new ObjectMessage(GameMessages.EmitVelocity, Sender: Rider,
                    Data: new Vector3(velocity, 0, 0)));
            }
        }
    }

    private int Resolve(string? name) => string.IsNullOrEmpty(name) ? -1 : World.FindRandom(name)?.Index ?? -1;

    private void Send(int group, int rider)
    {
        foreach (var message in _messages[group])
        {
            if (message.TargetType == MessageTarget.Player && rider > 0)
            {
                World.Send(rider, message.Build(Index, rider));
            }
            else
            {
                message.Send(World, Index, rider);
            }
        }
    }
}
