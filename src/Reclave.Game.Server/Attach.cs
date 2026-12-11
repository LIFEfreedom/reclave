using System.Numerics;
using System.Runtime.CompilerServices;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;

namespace Reclave.Game.Server;

/// <summary>FLAGS of the attach family (+580, GameClasses.dll 101D8E40).</summary>
[Flags]
public enum AttachOptions
{
    None = 0,

    /// <summary>The server moves the object along its path, solid; without it the object stays where it was made.</summary>
    GamePhysics = 0x1,

    /// <summary>Starts playing at its first refresh.</summary>
    AutoStart = 0x2,

    /// <summary>Stops at the end of its path (the start, in reverse).</summary>
    AutoReset = 0x4,

    Loop = 0x8,

    /// <summary>Turns back when something blocks it.</summary>
    AutoReverse = 0x10,

    /// <summary>Moves by the physics step, pushing what it meets, instead of being put in place.</summary>
    Pushing = 0x20,

    /// <summary>No matrix cache.</summary>
    Unreliable = 0x40,

    /// <summary>Impulses 0 and other step it a tick forwards or back within HANDDRIVEN_LIMITS.</summary>
    HandDriven = 0x80,

    /// <summary>A stop waits for the end of the loop.</summary>
    NeverInterrupt = 0x100,

    InvisibleWhenStopped = 0x200,

    /// <summary>Without NAVIGATION: the navigation grid does not see it.</summary>
    BlockNavigation = 0x400,

    /// <summary>Hidden, without physics and deaf to impulses until 0x100B.</summary>
    WaitSpawn = 0x800,

    /// <summary>A stop that NeverInterrupt put off.</summary>
    StopPending = 0x10000,
}

/// <summary>
/// The attach family (CWObject_Attach, GameClasses.dll; analysis/gameplay/world.md §Движущиеся
/// объекты): objects whose place is a function of their path time — hooks follow other objects,
/// engines turn, paths play baked keys. The server keeps the time machine (play, stop, reverse,
/// reset, impulses), the timeline of TIMEDMESSAGE / TIMEDSOUND records and JUMP, and moves only
/// objects with gamephysics, by the same matrix functions the clients draw every object with
/// (<see cref="AttachMotion"/>). Without gamephysics an object stays where it was made on the
/// server.
/// </summary>
public class AttachObject : ServerObject<AttachState>
{
    // The client's matrix function reads the attach targets, the object the path jumps on to and the
    // one whose time it follows: the client must have them.
    protected override void ClientNeeds(List<int> objects)
    {
        for (var point = 0; point < 4; point++)
        {
            if (AttachPoints.Target(Core, point) is > 0 and var target)
            {
                objects.Add(target);
            }
        }

        if (World[State.JumpTarget] is { IsDestroyed: false } jump && jump.Generation == State.JumpGeneration)
        {
            objects.Add(State.JumpTarget);
        }

        if (State.TimeOwner > 0)
        {
            objects.Add(State.TimeOwner);
        }
    }

    private static readonly System.Collections.Immutable.ImmutableArray<string> OptionNames =
        ["gamephysics", "autostart", "autoreset", "loop", "autoreverse", "pushing", "unreliable", "handdriven", "neverinterrupt", "inviswhenstopped", "blocknav", "waitspawn"];

    private static readonly System.Collections.Immutable.ImmutableArray<string> HandFlagNames = ["continueatlimit"];

    private readonly List<(float Time, SimpleMessage Message)> _timeline = [];
    private readonly (bool Set, Vector3 Position, string Target)[] _points = new (bool, Vector3, string)[4];
    private readonly AttachCache _cache = new();
    private int _next;
    private int _pause = -1;
    // ReviewV5 #252 (W5-1): "no activator" is the original 0 (100181A0 zeroes the field),
    // while -1 means the activator was lost. Slot 0 is never allocated, so (0, 0) is the zero.
    private ObjectReference _activator = new(0, 0);
    // docs/decisions.md, 62: whom $player means for this run of the timeline, and who is starting it.
    private ScriptLead _player;
    private ScriptLead _caller;
    private float _destroyTime = -1;
    private float _destroyPhysicsTime = -1;
    private float _damage;
    private float _handMin = float.MinValue;
    private float _handMax = float.MaxValue;
    private bool _continueAtLimit;
    private string? _jump;
    private Matrix4x4 _stepFrom;
    private Matrix4x4 _stepTo;

    /// <summary>FLAGS.</summary>
    public AttachOptions Options { get; set; }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write((int)Options); writer.Write((int)Kind); writer.Write(_next); writer.Write(_pause); writer.Write(_activator.Index); writer.Write(_activator.Generation);
        writer.Write(_player.Player?.Slot ?? -1); writer.Write(_player.StandIn);
        writer.Write(_destroyTime); writer.Write(_destroyPhysicsTime); writer.Write(_damage);
        writer.Write(_handMin); writer.Write(_handMax); writer.Write(_continueAtLimit); writer.Write(_jump ?? "");
        Matrix(_stepFrom); Matrix(_stepTo);
        void Matrix(Matrix4x4 matrix)
        {
            foreach (var value in new[] { matrix.M11, matrix.M12, matrix.M13, matrix.M14,
                matrix.M21, matrix.M22, matrix.M23, matrix.M24, matrix.M31, matrix.M32, matrix.M33, matrix.M34,
                matrix.M41, matrix.M42, matrix.M43, matrix.M44 }) { writer.Write(value); }
        }
    }

    /// <summary>The matrix function of the class (slot 31).</summary>
    public AttachKind Kind { get; init; } = AttachKind.Attach;

    /// <summary>The object's cache of its matrix by path time (10017B10).</summary>
    public AttachCache Cache => _cache;

    /// <summary>Whether the path plays.</summary>
    public bool IsRunning => (Core.Flags & AttachFlags.Running) != 0;

    /// <summary>The path time in seconds now (10019040).</summary>
    public float PathTime => AttachMotion.Time(World.AttachWorld(), View, World.Tick);

    /// <summary>The object's rest matrix R: where it stood when it appeared.</summary>
    public Matrix4x4 RestMatrix => State.Rest;

    /// <summary>The matrix at the current tick, as clients see the object then.</summary>
    public Matrix4x4 CurrentMatrix => MatrixAt(PathTime);

    /// <summary>The object as the matrix functions see it.</summary>
    public AttachView View => new(Index, Kind, Core, State, World.WorldMatrix(Index));

    /// <summary>The matrix at a path time, through the cache.</summary>
    public Matrix4x4 MatrixAt(float time) => AttachMotion.Cached(World.AttachWorld(), View, time, World.Tick, 0);

    /// <summary>
    /// Defaults (100181A0): no base OnCreate — the time and the first refresh stay 0; the family's
    /// mark; the paths are the world's record 0.
    /// </summary>
    protected override void OnCreate()
    {
        Core.Flags |= AttachFlags.Family;
        State.PathResource = (ushort)World.Resources.GetOrAdd("XWD:$WORLD:0");
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value;
        switch (key)
        {
            case "FRICTION":
            case "SHRINK":
            case "ELASTICITY":
            case "DENSITY":
            case "VELOCITY":
            case "STOPPED":
            case "UNSTABLE":
            case "ATTACH_LINE0":
            case "ATTACH_LINE1":
            case "HELPAXIS":
                return true;
            case "BSPMODELINDEX":
                Core.SetModel(0, World.Resources.WorldModel(KeyFlags.Number(value)));
                return true;
            case "DESTROYTIME":
                _destroyTime = ObjectPlacement.ParseFloat(value);
                return true;
            case "DESTROYPHYSTIME":
                _destroyPhysicsTime = ObjectPlacement.ParseFloat(value);
                return true;
            case "DAMAGE":
                _damage = ObjectPlacement.ParseFloat(value);
                return true;
            case "FLAGS":
                Options = (AttachOptions)KeyFlags.Parse(value, OptionNames);
                return true;
            case "HANDDRIVEN_LIMITS":
                var limits = value.Split(',');
                _handMin = ObjectPlacement.ParseFloat(limits[0]);
                _handMax = limits.Length > 1 ? ObjectPlacement.ParseFloat(limits[1]) : 0;
                return true;
            case "HANDDRIVEN_FLAGS":
                _continueAtLimit = (KeyFlags.Parse(value, HandFlagNames) & 1) != 0;
                return true;
            case "LIGHTINGMODE":
                State.LightingMode = (byte)KeyFlags.Number(value);
                return true;
            case "JUMP":
                _jump = value;
                return true;
            case "RUNNING":
                Options |= AttachOptions.AutoStart;
                return true;
            case "GAMEPHYSICS":
                Options |= AttachOptions.GamePhysics;
                return true;
        }

        if (key.StartsWith("TIMEDSOUND", StringComparison.Ordinal))
        {
            AddTimedSound(value);
            return true;
        }

        if (key.StartsWith("TIMEDMESSAGE", StringComparison.Ordinal))
        {
            AddTimedMessage(value);
            return true;
        }

        return ModelKeys.Evaluate(this, key, node) || base.OnEvalKey(key, node);
    }

    /// <summary>
    /// Once the keys are read (10017370): a waiting object hides (INVISIBLE + NOREFRESH), any other
    /// appears; loop, unreliable and inviswhenstopped go to the client flags; the rest matrix is where
    /// the object stands now. The base's PHYSPRIM state is not applied, as in the engine.
    /// </summary>
    protected override void OnFinishEvalKeys()
    {
        if ((Options & AttachOptions.WaitSpawn) != 0)
        {
            Core.Flags |= ObjectFlags.Invisible | ObjectFlags.NoRefresh;
        }
        else
        {
            Appear();
        }

        if ((Options & AttachOptions.Loop) != 0)
        {
            Core.Flags |= AttachFlags.Loop;
        }

        if ((Options & AttachOptions.Unreliable) != 0)
        {
            Core.Flags |= AttachFlags.Unreliable;
        }

        if ((Options & AttachOptions.InvisibleWhenStopped) != 0)
        {
            Core.Flags |= AttachFlags.InvisibleWhenStopped;
        }

        // Two objects of one world were marked by name (LinkInfinite + unreliable).
        if (Name is "LUCKA_H" or "HANGBRO" && World.WorldName.Equals("Ark_Moor_L", StringComparison.OrdinalIgnoreCase))
        {
            Core.Flags |= AttachFlags.Unreliable | ObjectFlags.LinkInfinite;
        }

        // Р15 (#91): второй из двух одноимённых путей управляет только pickcoin_e1b.
        // Его собственное событие обращается к pickcoin_e1_sb; разделяем определения.
        if (Kind == AttachKind.Path && Name == "PICKCOIN_E1_S"
            && World.WorldName.Equals("Outland_Wastes", StringComparison.OrdinalIgnoreCase)
            && _timeline.Count == 2 && _timeline[0].Time == 0 && _timeline[1].Time == 0
            && _timeline[0].Message == SimpleMessage.Parse("0x111;pickcoin_e1b;0;")
            && _timeline[1].Message == SimpleMessage.Parse("0x111;pickcoin_e1b;24;1"))
        { ServerWorld.EvalKey(this, new RegistryNode("TARGETNAME", "pickcoin_e1_sb")); }

        UpdateRest();
    }

    /// <summary>The outer matrix a prefab or template placed the object with (10018F30): points and paths move with it.</summary>
    protected override void OnTransform(in Matrix4x4 matrix)
    {
        for (var k = 0; k < _points.Length; k++)
        {
            _points[k].Position = Vector3.Transform(_points[k].Position, matrix);
        }

        if (!AttachMotion.Equal(State.Outer, matrix, 0.0001f))
        {
            State.SetOuter(matrix);
        }

        OnTransformAxis(matrix);
    }

    /// <summary>
    /// When the world is spawned (10018D90): PARENT, then precache of the timeline's messages, the
    /// attach points resolved to their targets, and JUMP.
    /// </summary>
    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        foreach (var (_, message) in _timeline)
        {
            message.SendPrecache(World, Index);
        }

        ResolvePoints();
        if (_jump is { Length: > 0 } jump)
        {
            var parts = jump.Split([',', ';', ' '], 2);
            var time = ObjectPlacement.ParseFloat(parts[0]);
            var target = parts.Length > 1 ? World.FindRandom(parts[1].Trim()) : null;
            State.JumpTick = (int)Math.Round(time * 20.0, MidpointRounding.ToEven) - 1;
            State.JumpTarget = (ushort)(target?.Index ?? 0);
            State.JumpGeneration = target?.Generation ?? 0;
        }

        _jump = null;
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case ObjectMessages.Impulse:
                if ((Options & AttachOptions.WaitSpawn) == 0)
                {
                    Impulse(message.Param0, message.Sender, message.Param1);
                }

                return 1;
            case GameMessages.WaitSpawn:
                if ((Options & AttachOptions.WaitSpawn) == 0)
                {
                    return 0;
                }

                Options &= ~AttachOptions.WaitSpawn;
                Appear();
                return 1;
            case ObjectMessages.GetWorldMatrix:
            {
                var time = PathTime;
                if (State.JumpTick > 0 && time > State.JumpTick * 0.05f && World[State.JumpTarget] is { } jump
                    && jump.Generation == State.JumpGeneration)
                {
                    return World.Send(State.JumpTarget, message);
                }

                if (message.Data is StrongBox<Matrix4x4> box)
                {
                    box.Value = MatrixAt(time);
                }

                return 1;
            }

            case GameMessages.MatrixAtTime when message.Data is PathQuery query:
                query.Matrix = AttachMotion.MatrixAt(World.AttachWorld(), View, query.Time, World.Tick, 0);
                return 1;
            case GameMessages.RestMatrix when message.Data is StrongBox<Matrix4x4> rest:
                rest.Value = State.Rest;
                return 1;
            case GameMessages.SetTimeOwner:
                State.TimeOwner = (ushort)message.Param0;
                return 1;
            case GameMessages.MatrixNow when message.Data is StrongBox<Matrix4x4> now:
                now.Value = CurrentMatrix;
                return 1;
            case GameMessages.ModelParameter:
                Core.Data3 = ~message.Param0;
                return base.OnMessage(message);
            default:
                return base.OnMessage(message);
        }
    }

    /// <summary>
    /// Once a tick (100195B0): autostart, the timeline, then — with gamephysics — the move to the
    /// path's matrix: pushing by the physics step, otherwise put in place; blocked, it turns back
    /// (autoreverse), or at a big step damages what stands there and, if still blocked, goes through
    /// without its primitive until the path lets it back. DESTROYPHYSTIME takes the physics away,
    /// DESTROYTIME the object.
    /// </summary>
    protected override void OnRefresh()
    {
        if ((Options & AttachOptions.AutoStart) != 0)
        {
            Play(Core.Anim2 + 1);
            Options &= ~AttachOptions.AutoStart;
        }

        var time = Advance();
        if ((Core.Flags & AttachFlags.NonSolid) != 0)
        {
            World.Physics.PlaceInWorld(Index, MatrixAt(time));
            var state = Core.Physics;
            state.SetPrimitive(PrimitiveType.Model, Vector3.Zero, model: Core.Model0);
            state.Flags = PhysicsFlags.Rotation | PhysicsFlags.Pusher;
            state.Collision = CollisionFlags.PhysModel | CollisionFlags.PhysObject;
            if (World.Physics.SetPhysics(Index, state))
            {
                Core.Flags &= ~AttachFlags.NonSolid;
            }
        }
        else if ((Core.Flags & AttachFlags.GamePhysics) != 0)
        {
            MoveAlong(time);
        }

        if (_destroyPhysicsTime > 0 && _destroyPhysicsTime <= time)
        {
            Options &= ~AttachOptions.GamePhysics;
            var none = PhysicsState.Default;
            World.Physics.SetPhysics(Index, none);
            Core.Flags &= ~(AttachFlags.GamePhysics | AttachFlags.Pushing | AttachFlags.NonSolid);
            _destroyPhysicsTime = -1;
        }

        if (_destroyTime > 0 && _destroyTime <= time)
        {
            Core.Sound0 = 0;
            Core.Sound1 = 0;
            World.Destroy(Index);
        }
    }

    /// <summary>
    /// Event 6 from the physics step of a pushing object (10017C60): a big step (more than √50 units or
    /// a turn past cos 0.9) hurts what it pushes by DAMAGE.
    /// </summary>
    protected override int OnPhysicsEvent(PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info)
    {
        if (code == PhysicsEvent.Pushing && _damage > 0 && IsBigStep(_stepFrom, _stepTo, 50))
        {
            World.Send(other, new ObjectMessage(GameMessages.Damage, 0, 0, Index, Data: new DamageInfo(unchecked((ushort)(int)_damage), DamageType.None)));
        }

        return base.OnPhysicsEvent(code, other, time, step, value, info);
    }

    /// <summary>Slot 33: starts playing. The base continues from where it stopped; the sequence is the paths' business.</summary>
    protected virtual void Play(int sequence)
    {
        if (IsRunning)
        {
            return;
        }

        Core.Flags |= AttachFlags.Running;
        Core.AnimationTick = StartTick(Core.AnimationTick);
        Advance();
    }

    /// <summary>
    /// The start tick from which the path time is <paramref name="stored"/> ticks now and runs its
    /// direction. The engine starts from now − stored whatever the direction, so a stopped path
    /// reversed and played again went on from −t (Р15; Reverse on the run keeps the time).
    /// </summary>
    protected float StartTick(float stored) => (Core.Flags & AttachFlags.Reverse) != 0 ? World.Tick + stored : World.Tick - stored;

    /// <summary>Slot 45: how long the path lasts, −1 for no end.</summary>
    protected virtual float Duration() => -1;

    /// <summary>Slot 36: to the end of the path; nothing for the base.</summary>
    protected virtual void GotoEnd()
    {
    }

    /// <summary>The axis keys of the subclasses turn with an outer matrix.</summary>
    protected virtual void OnTransformAxis(in Matrix4x4 matrix)
    {
    }

    /// <summary>ATTACH-style keys: "x,y,z,name" sets point <paramref name="point"/> in world coordinates (100174B0).</summary>
    protected void SetPoint(int point, string value)
    {
        var fields = value.Split(',');
        var position = new Vector3(
            ObjectPlacement.ParseFloat(fields.Length > 0 ? fields[0] : ""),
            ObjectPlacement.ParseFloat(fields.Length > 1 ? fields[1] : ""),
            ObjectPlacement.ParseFloat(fields.Length > 2 ? fields[2] : ""));
        var target = fields.Length > 3 ? World.Name(fields[3]) : "";
        _points[point] = (true, position, target);
    }

    /// <summary>
    /// Slot 32: stops (NeverInterrupt puts it off to the loop's end) keeping the path time; reverse
    /// always ends. The engine keeps now − start, which in reverse is the time with a minus (Р15).
    /// </summary>
    protected void Stop()
    {
        if (IsRunning)
        {
            if ((Options & AttachOptions.NeverInterrupt) != 0)
            {
                Options |= AttachOptions.StopPending;
            }
            else
            {
                Core.Flags &= ~AttachFlags.Running;
                Core.AnimationTick = (Core.Flags & AttachFlags.Reverse) != 0 ? Core.AnimationTick - World.Tick : World.Tick - Core.AnimationTick;
                World.Physics.SetMotion(Index, new Motion(Vector3.UnitX, 0, Vector3.Zero));
            }
        }

        Core.Flags &= ~AttachFlags.Reverse;
    }

    /// <summary>Slot 42: the time now, after the loop's wrap and the timeline's messages up to it.</summary>
    protected float Advance()
    {
        var time = PathTime;
        if (IsRunning && (Core.Flags & AttachFlags.Loop) != 0)
        {
            var duration = Duration();
            if (_timeline.Count > 0)
            {
                duration = MathF.Max(duration, _timeline[^1].Time);
            }

            if (duration != -1 && time >= duration)
            {
                Dispatch(time + 0.001f);
                Core.AnimationTick = (float)(Core.AnimationTick + (duration * 20.0));
                time = PathTime;
                RestartTimeline();
            }

            if (time < 0.0499 && (Options & AttachOptions.StopPending) != 0)
            {
                var options = Options;
                Options &= ~AttachOptions.NeverInterrupt;
                Stop();
                Options = options & ~AttachOptions.StopPending;
            }
        }

        Dispatch(time);
        return time;
    }

    /// <summary>Запрос времени слота 42 исполняет TIMEDMESSAGE до чтения следующей матрицы Dragon.</summary>
    internal float AdvanceTime() => Advance();

    /// <summary>The timeline from the next record (10019150); impulses may restart it (EP Play).</summary>
    protected void RestartTimeline()
    {
        _next = 0;
        _player = _caller;
    }

    /// <summary>The last record's time, or −1.</summary>
    protected float TimelineEnd => _timeline.Count > 0 ? _timeline[^1].Time : -1;


    // ReviewV5 #252 (W5-1): the original sends 0 with no activator (1006E760 turns it into
    // player 0); a stored reference that went stale still resolves to -1 and stays a no-op.
    private int ResolveActivator() => _activator.Index == 0 ? 0 : World.Resolve(_activator);

    // The player an impulse is about: the one the path that sent it keeps to, the one who set off the
    // trigger and left before its delay was over, or the one who plays its sender; none when no player
    // has a part in it.
    private ScriptLead CallerOf(int sender, int source) => World[source] switch
    {
        AttachObject { _player: { Player: not null } lead } => lead,
        TriggerExtObject { Lead: var lead } when lead.IsGone(World) => lead,
        _ => new(World.PlayerOfObject(sender)),
    };

    // The character $player means to the records of this run. A script takes the controls, hides the
    // hero and gives both back in records seconds apart, often on several paths: chosen anew for each
    // record, the nearest player was one for the first and another for the last (ReviewV10 W-1). So a
    // run keeps to one player, in whatever body, until its timeline begins again or the player leaves.
    private ScriptLead RunPlayer() => _player = _player.Current(World, Index, ResolveActivator());

    // Slot 37: shows the object; with gamephysics its model becomes the primitive (NAVIGATION unless
    // blocknav) and the server moves it from now on.
    private void Appear()
    {
        Core.Flags &= ~(ObjectFlags.Invisible | ObjectFlags.NoRefresh);
        if ((Options & AttachOptions.GamePhysics) != 0)
        {
            var collision = CollisionFlags.PhysModel | CollisionFlags.PhysObject;
            if ((Options & AttachOptions.BlockNavigation) == 0)
            {
                collision |= CollisionFlags.Navigation;
            }

            if (Core.Model0 > 0)
            {
                ModelKeys.SetPhysics(this, Core.Model0, PhysicsFlags.Rotation | PhysicsFlags.Pusher, warn: false, collision);
            }

            Core.Flags |= AttachFlags.GamePhysics | ((Options & AttachOptions.Pushing) != 0 ? AttachFlags.Pushing : ObjectFlags.None);
        }
    }

    // Slot 41: the rest matrix is where the object stands.
    private void UpdateRest()
    {
        var world = World.WorldMatrix(Index);
        if (!AttachMotion.Equal(State.Rest, world, 0.0001f))
        {
            State.SetRest(world);
        }
    }

    // Slot 38 (1001CA10): a paused timeline waits for its impulse; handdriven steps; otherwise
    // 0 stops, −1 resets, −2 reverses, −3 goes to the end, anything else plays with the sender as
    // activator.
    private void Impulse(int value, int sender, int source)
    {
        if (_pause != -1)
        {
            if (value == _pause)
            {
                _pause = -1;
                PlayFor(CallerOf(sender, source), Core.Anim2 + 1);
            }

            return;
        }

        if ((Options & AttachOptions.HandDriven) != 0)
        {
            if (IsRunning)
            {
                return;
            }

            Core.AnimationTick += value == 0 ? 1 : -1;
            var time = PathTime;
            if (time < _handMin)
            {
                if (_continueAtLimit)
                {
                    Reverse();
                    Play(Core.Anim2 + 1);
                }
                else
                {
                    Core.AnimationTick += 1;
                }
            }
            else if (time > _handMax)
            {
                if (_continueAtLimit)
                {
                    Play(Core.Anim2 + 1);
                }
                else
                {
                    Core.AnimationTick -= 1;
                }
            }

            return;
        }

        switch (value)
        {
            case 0:
                Stop();
                break;
            case -1:
                Stop();
                Core.AnimationTick = 0;
                break;
            case -2:
                Reverse();
                break;
            case -3:
                GotoEnd();
                break;
            default:
                _activator = sender == 0 ? new ObjectReference(0, 0) : World.Reference(sender);
                PlayFor(CallerOf(sender, source), value);
                break;
        }
    }

    // Plays for a player: a run that begins is about this one, a run under way keeps its own.
    private void PlayFor(ScriptLead caller, int sequence)
    {
        if (_caller.Player is null) { _caller = caller; }
        if (_player.Player is null) { _player = _caller; }
        Play(sequence);
        _caller = default;
    }

    // Slot 35: the time runs the other way, continuously while playing.
    private void Reverse()
    {
        Core.Flags ^= AttachFlags.Reverse;
        if (IsRunning)
        {
            Core.AnimationTick = World.Tick + (World.Tick - Core.AnimationTick);
        }
    }

    // Records whose time is before the time + 0.001, in order; code 1 pauses the path until impulse
    // P0; JUMP's impulse goes a tick before its time.
    private void Dispatch(float time)
    {
        if (!IsRunning || _next < 0)
        {
            return;
        }

        if (State.JumpTick > 0 && (int)Math.Round(time * 20.0, MidpointRounding.ToEven) == State.JumpTick
            && World[State.JumpTarget] is { IsDestroyed: false } jump && jump.Generation == State.JumpGeneration)
        {
            // This impulse does not name its path, unlike a record's: the next one is told by hand
            // whom the run is about.
            var next = jump as AttachObject;
            if (next is not null) { next._caller = _player; }
            World.Send(State.JumpTarget, new ObjectMessage(ObjectMessages.Impulse, 1, 0, ResolveActivator()));
            if (next is not null) { next._caller = default; }
        }

        while (IsRunning && _next < _timeline.Count && _pause == -1 && time + 0.001f > _timeline[_next].Time)
        {
            var message = _timeline[_next].Message;
            if (message.Code == 1)
            {
                _pause = message.Param0;
                Stop();
            }
            else
            {
                var lead = message.TargetType == MessageTarget.Player ? RunPlayer() : default;
                if (!lead.StandIn || !ScriptLead.Harms(message))
                {
                    message.Send(World, Index, ResolveActivator(), lead.Player?.Object ?? 0);
                }
            }

            _next++;
        }
    }

    // The gamephysics move of a tick (100195B0).
    private void MoveAlong(float time)
    {
        var target = MatrixAt(time);
        var current = World.WorldMatrix(Index);
        if (AttachMotion.Equal(target, current, 0.01f))
        {
            if ((Options & AttachOptions.Pushing) != 0)
            {
                World.Physics.SetVelocity(Index, Vector3.Zero);
            }

            return;
        }

        if ((Options & AttachOptions.Pushing) != 0)
        {
            _stepFrom = current;
            _stepTo = target;
            var parameters = default(MoveParameters);
            World.Physics.MoveToWorld(Index, target, ref parameters);
        }
        else if (!World.Physics.PlaceInWorld(Index, target))
        {
            if ((Options & AttachOptions.AutoReverse) != 0)
            {
                Reverse();
            }
            else if (IsBigStep(current, target, 30 * 30))
            {
                var placed = false;
                if (_damage > 0)
                {
                    HurtWhatBlocks(target);
                    placed = World.Physics.PlaceInWorld(Index, target);
                }

                if (!placed)
                {
                    Core.Flags |= AttachFlags.NonSolid;
                    ModelKeys.ClearPhysics(this);
                    World.Physics.PlaceInWorld(Index, target);
                }
            }
        }

        if (!IsRunning)
        {
            World.Physics.SetVelocity(Index, Vector3.Zero);
        }
    }

    // A step that jumps (more than √limit units) or turns (an axis past cos 0.9).
    private static bool IsBigStep(in Matrix4x4 from, in Matrix4x4 to, float limit)
    {
        if (Vector3.DistanceSquared(from.Translation, to.Translation) > limit)
        {
            return true;
        }

        return MathF.Abs((from.M11 * to.M11) + (from.M12 * to.M12) + (from.M13 * to.M13)) < 0.8999999762f
            || MathF.Abs((from.M21 * to.M21) + (from.M22 * to.M22) + (from.M23 * to.M23)) < 0.8999999762f
            || MathF.Abs((from.M31 * to.M31) + (from.M32 * to.M32) + (from.M33 * to.M33)) < 0.8999999762f;
    }

    // DAMAGE to everything the object's state touches at the target, from sender 0.
    private void HurtWhatBlocks(in Matrix4x4 target)
    {
        var selection = World.Physics.PushEmptySelection();
        List<int> victims;
        try
        {
            World.Physics.SelectIntersecting(selection, target, Core.Physics);
            victims = [.. World.Physics.GetSelection(selection)];
        }
        finally
        {
            World.Physics.PopSelection();
        }

        var damage = new DamageInfo(unchecked((ushort)(int)_damage), DamageType.None);
        foreach (var victim in victims)
        {
            World.Send(victim, new ObjectMessage(GameMessages.Damage, 0, 0, 0, Data: damage));
        }
    }

    // Slot 40 (10017860): each set point's target is the object with its name if that is of the
    // family, else the object itself; the point goes to the data words relative to where it stands.
    private void ResolvePoints()
    {
        Core.Data0 = 0;
        Core.Data1 = 0;
        var origin = World.WorldMatrix(Index).Translation;
        for (var k = 0; k < _points.Length; k++)
        {
            var (set, position, name) = _points[k];
            if (!set)
            {
                continue;
            }

            var target = Index;
            if (name.Length > 0 && World.FindRandom(name) is AttachObject found)
            {
                target = found.Index;
            }

            AttachPoints.SetTarget(ref Core, k, target);
            AttachPoints.SetOffset(ref Core, k, position - origin);
        }
    }

    // TIMEDSOUND "time sound": a record 0x31 to the object itself; a value without a separator is
    // skipped.
    private void AddTimedSound(string value)
    {
        var (time, sound) = SplitTimedSound(value);
        if (sound.Length > 0)
        {
            Insert(time, new SimpleMessage(ObjectMessages.PlaySound, "", MessageTarget.This, 0, sound));
        }
    }

    /// <summary>
    /// A TIMEDSOUND value as time and sound name (10018330): split at the first ';', ',' or space. A
    /// comma between digits is a decimal one — "5,0, rock_roll04b" plays rock_roll04b at 5 s; the
    /// engine split it there and looked for a sound "0, rock_roll04b" (Р15).
    /// </summary>
    public static (float Time, string Sound) SplitTimedSound(string value)
    {
        var separator = value.IndexOfAny([';', ',', ' ']);
        if (separator > 0 && value[separator] == ',' && char.IsAsciiDigit(value[separator - 1])
            && separator + 1 < value.Length && char.IsAsciiDigit(value[separator + 1]))
        {
            var fraction = separator + 1;
            while (fraction < value.Length && char.IsAsciiDigit(value[fraction]))
            {
                fraction++;
            }

            if (fraction < value.Length && value[fraction] is ';' or ',' or ' ')
            {
                var number = value[..separator] + "." + value[(separator + 1)..fraction];
                return (ObjectPlacement.ParseFloat(number), value[(fraction + 1)..].Trim());
            }
        }

        return separator < 0
            ? (ObjectPlacement.ParseFloat(value), "")
            : (ObjectPlacement.ParseFloat(value[..separator]), value[(separator + 1)..].Trim());
    }

    // TIMEDMESSAGE "time;CODE;TARGET;P0;STRING"; an impulse at time 0 to an empty target or <NULL>
    // is dropped ($this is kept).
    private void AddTimedMessage(string value)
    {
        var separator = value.IndexOf(';', StringComparison.Ordinal);
        var time = ObjectPlacement.ParseFloat(separator < 0 ? value : value[..separator]);
        var message = SimpleMessage.Parse(separator < 0 ? "" : value[(separator + 1)..], World.NamePrefix);
        if (message.Code == ObjectMessages.Impulse && time == 0 && message.Target is "" or "<NULL>")
        {
            return;
        }

        Insert(time, message);
    }

    // Before the first record of a later time: equal times keep key order (100177A0).
    private void Insert(float time, SimpleMessage message)
    {
        var at = _timeline.FindIndex(record => record.Time > time);
        _timeline.Insert(at < 0 ? _timeline.Count : at, (time, message));
    }
}

/// <summary>
/// The hooks and engines (Hook 1001A140 and its subclasses): ATTACH gives point 0 — for a path,
/// what carries it — and the subclasses their other points; AXIS and HELPAXIS the axis.
/// </summary>
public class HookObject : AttachObject
{
    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value;
        switch (key)
        {
            case "ATTACH":
                SetPoint(0, value);
                return true;
            case "ATTACH_TARGET" when Kind == AttachKind.HookToTarget:
                SetPoint(1, value);
                return true;
            case "ATTACH_LINE0" when Kind == AttachKind.HookToLine:
                SetPoint(1, value);
                return true;
            case "ATTACH_LINE1" when Kind == AttachKind.HookToLine:
                SetPoint(2, value);
                return true;
            case "ATTACH_RADIUS" when Kind == AttachKind.EngineWheel:
                SetPoint(1, value);
                return true;
            case "AXIS" or "HELPAXIS" when Kind is AttachKind.EngineRotate or AttachKind.EngineWheel or AttachKind.HookToTarget or AttachKind.HookToLine:
                var axis = ObjectPlacement.ParseVector(value);
                State.Axis = axis.LengthSquared() > 0 ? Vector3.Normalize(axis) : axis;
                if (key == "HELPAXIS")
                {
                    Core.Flags |= AttachFlags.HelpAxis;
                }

                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnTransformAxis(in Matrix4x4 matrix) => State.Axis = Vector3.TransformNormal(State.Axis, matrix);
}

/// <summary>
/// <c>engine_rotate</c> (1001A360, 10017050): turns SPEED turns a second (plus ACCELERATION·t²) about
/// its axis, looping; INTERVAL "turn,pause" makes it stop for the pause after every turn part and
/// ends the loop.
/// </summary>
public sealed class EngineRotateObject : HookObject
{
    public EngineRotateObject()
    {
        Kind = AttachKind.EngineRotate;
        Core.Flags |= AttachFlags.Loop;
        Core.Data6 = BitConverter.SingleToInt32Bits(1);
        Core.Data7 = BitConverter.SingleToInt32Bits(0.25f);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "INTERVAL":
                var parts = node.Value.Split(',');
                Core.Data6 = BitConverter.SingleToInt32Bits(ObjectPlacement.ParseFloat(parts[0]));
                Core.Data5 = BitConverter.SingleToInt32Bits(parts.Length > 1 ? ObjectPlacement.ParseFloat(parts[1]) : 0);
                Core.Flags &= ~AttachFlags.Loop;
                return true;
            case "SPEED":
                Core.Data7 = BitConverter.SingleToInt32Bits(ObjectPlacement.ParseFloat(node.Value));
                return true;
            case "ACCELERATION":
                Core.Data4 = BitConverter.SingleToInt32Bits(ObjectPlacement.ParseFloat(node.Value));
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override float Duration()
    {
        var (acceleration, _, _, speed) = AttachPoints.Rotation(Core);
        return acceleration != 0 || speed == 0 ? -1 : 1 / speed;
    }
}

/// <summary>
/// <c>engine_path</c>, <c>dynamic</c> (1001C030, 10017610, 1001C220, 1001BFA0): plays a sequence of
/// its baked path (RESOURCEDATA the element, TYPE the interpolation); impulse N plays sequence N − 1,
/// continuing when it is the one that stopped; autoreset stops it at the end, where a USERPORTAL it
/// controls closes.
/// </summary>
public class EnginePathObject : HookObject
{
    private bool _played;
    private string? _portal;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_played); writer.Write(_bridgeReversedTick);
    }

    public override Box3? VisibilityBounds
    {
        get
        {
            foreach (var resource in (ReadOnlySpan<ushort>)[Core.Model0, Core.Model1, Core.Model2])
            {
                var name = World.Resources.NameOf(resource);
                if (name.Equals("CTM:Fuse", StringComparison.OrdinalIgnoreCase) || name.StartsWith("CTM:Fuse:", StringComparison.OrdinalIgnoreCase))
                    return AttachMotion.PathBox(World.AttachWorld(), View, World.Tick, 32);
            }
            return null;
        }
    }

    public EnginePathObject()
    {
        Kind = AttachKind.Path;
        Core.Anim0 = -1;
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (!World.WorldName.Equals("Zuranas_Mansion", StringComparison.OrdinalIgnoreCase)
            || (Options & (AttachOptions.AutoStart | AttachOptions.Loop)) != (AttachOptions.AutoStart | AttachOptions.Loop)) { return; }
        var name = World.Resources.NameOf(Core.Model0);
        if (!name.StartsWith("CTM:particles:", StringComparison.OrdinalIgnoreCase)) { return; }
        // Р15: у двух слоёв водопада пропущен ct. Путь зациклен на 1с, жизнь частиц — 1.08с;
        // время частиц должно идти непрерывно, а движение эмиттера остаётся временем пути.
        if (Core.Anim0 == 233 && name.Contains("SU=p_waterbeed05,", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(",FL=align", StringComparison.OrdinalIgnoreCase))
        { Core.SetModel(0, World.Resources.GetOrAdd(name + "+ct")); }
        else if (Core.Anim0 == 234 && name.Contains("SU=p_smokeblob01b,", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(",PP=2", StringComparison.OrdinalIgnoreCase) && !name.Contains(",FL=", StringComparison.OrdinalIgnoreCase))
        { Core.SetModel(0, World.Resources.GetOrAdd(name + ",FL=ct")); }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "RESOURCEDATA":
                Core.Anim0 = (short)KeyFlags.Number(node.Value);
                return true;
            case "TYPE":
                Core.Anim1 = (short)KeyFlags.Number(node.Value);
                return true;
            case "USERPORTAL":
                _portal = node.Value;
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        if (!string.IsNullOrEmpty(_portal))
        {
            World.Send(_portal, new ObjectMessage(GameMessages.PortalController, 0, 0, Index));
        }
    }

    /// <summary>
    /// The bridges of Eam4 «The Duel» (path1, path2; owner, 2026-11-29). Their scripts play the path
    /// out while someone stands at the ledge or on the bridge, and back (impulse −2, then 1) when
    /// nobody does. Without AUTORESET a path runs on past its end, so the way back first wound the
    /// overrun off (seconds of a bridge standing still), then ran below zero — the bridge flew on
    /// through the wall and the next call was lost on a path still running. Here a bridge stops at
    /// either end, starts out again from home, and a call on the way home turns it round.
    /// </summary>
    private bool Eam4Bridge => Name is "PATH1" or "PATH2" && World.WorldName.Equals("Eam4", StringComparison.OrdinalIgnoreCase);

    private void HoldEam4Bridge()
    {
        if (!IsRunning) { return; }
        var time = PathTime;
        var duration = Duration();
        if ((Core.Flags & AttachFlags.Reverse) != 0)
        {
            if (time > 0) { return; }
            Stop();
            Core.Flags &= ~AttachFlags.Reverse;
            Core.AnimationTick = 0;
        }
        else if (duration >= 0 && time >= duration)
        {
            Stop();
            Core.AnimationTick = duration * 20;
        }
    }

    // The tick of the last impulse −2 a bridge of Eam4 got: its script sends 1 right after −2 (Play,
    // which a running path ignores), and that 1 is no call.
    private int _bridgeReversedTick = -1;

    /// <summary>
    /// The_Guardian's point of no return (owner, 2026-12-03; decisions.md 53). Trigger #726 fires
    /// trapped_s once, for the player who crosses it: the door's trigger goes and the solid barrier
    /// trapped_gfx shuts the doorway behind him. In the single-player original that is the trap at the
    /// hero's back; in coop a partner still before the door was shut out of the boss for good. Living
    /// players on the near side of the barrier are put beside the one who fired it.
    /// </summary>
    private bool GuardianTrap => string.Equals(Name, "trapped_s", StringComparison.OrdinalIgnoreCase)
        && World.WorldName.Equals("The_Guardian", StringComparison.OrdinalIgnoreCase);

    // Where the trap was sprung and the barrier's y; null until then.
    private (Matrix4x4 At, float Wall)? _guardianTrap;

    /// <summary>
    /// Where a player enters once the trap of The_Guardian is shut (ReviewV10 W-6): beside a living one
    /// past the barrier, else where it was sprung — the starts lie before the barrier, with no way on.
    /// Null before that and in every other world.
    /// </summary>
    internal static Matrix4x4? EntryPastGuardianTrap(ServerWorld world)
    {
        if (world.Objects.OfType<EnginePathObject>().FirstOrDefault(path => path._guardianTrap is not null)?._guardianTrap is not { } trap) { return null; }
        foreach (var index in world.PlayerObjects)
        {
            if (world[index] is CharacterObject { IsDestroyed: false, IsDead: false, IsSpectator: false, IsWaitingToSpawn: false, IsWaitingForPlace: false }
                && world.WorldMatrix(index) is var at && at.Translation.Y >= trap.Wall) { return Matrix4x4.CreateTranslation(at.Translation); }
        }

        return trap.At;
    }

    private void GatherBeforeGuardianTrap(int activator)
    {
        if (World[activator] is not CharacterObject { PlayerNumber: >= 0 } leader
            || World.FindRandom("trapped_gfx") is not { } barrier) { return; }
        var wall = World.WorldMatrix(barrier.Index).Translation.Y;
        _guardianTrap = (Matrix4x4.CreateTranslation(World.WorldMatrix(leader.Index).Translation), wall);
        foreach (var index in World.PlayerObjects)
        {
            if (index == leader.Index || World[index] is not CharacterObject
                { IsDead: false, IsSpectator: false, IsWaitingToSpawn: false, IsWaitingForPlace: false } partner
                || World.WorldMatrix(index).Translation.Y >= wall) { continue; }
            partner.MoveBeside(leader.Index);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == ObjectMessages.Impulse && message.Param0 == 1 && GuardianTrap) { GatherBeforeGuardianTrap(message.Sender); }
        if (message.Code == ObjectMessages.Impulse && message.Param0 == -2 && Eam4Bridge) { _bridgeReversedTick = World.Tick; }
        if (message.Code == ObjectMessages.Impulse && message.Param0 == 1 && IsRunning
            && (Core.Flags & AttachFlags.Reverse) != 0 && _bridgeReversedTick != World.Tick && Eam4Bridge)
        {
            // Called on the way home: out again from where it is.
            Core.Flags &= ~AttachFlags.Reverse;
            Core.AnimationTick = World.Tick + (World.Tick - Core.AnimationTick);
            return 1;
        }

        return base.OnMessage(message);
    }

    protected override void OnRefresh()
    {
        if (Eam4Bridge) { HoldEam4Bridge(); }
        if (IsRunning && (Options & AttachOptions.AutoReset) != 0)
        {
            var time = PathTime;
            var stop = false;
            if ((Core.Flags & AttachFlags.Reverse) != 0)
            {
                stop = time <= 0;
            }
            else
            {
                var duration = MathF.Max(Duration(), TimelineEnd);
                stop = duration != -1 && time > duration;
            }

            if (stop)
            {
                Stop();
                if (!string.IsNullOrEmpty(_portal))
                {
                    World.Send(_portal, new ObjectMessage(GameMessages.PortalState, 0, 0, Index));
                }

                _played = true;
            }
        }

        base.OnRefresh();
    }

    protected override void Play(int sequence)
    {
        if (IsRunning)
        {
            return;
        }

        Core.Flags |= AttachFlags.Running;
        if (sequence - 1 == Core.Anim2)
        {
            if (_played)
            {
                Core.AnimationTick = World.Tick;
                RestartTimeline();
                _played = false;
            }
            else
            {
                Core.AnimationTick = StartTick(Core.AnimationTick);
            }
        }
        else
        {
            Core.AnimationTick = World.Tick;
            Core.Anim2 = (short)(sequence - 1);
            RestartTimeline();
        }

        if (!string.IsNullOrEmpty(_portal))
        {
            World.Send(_portal, new ObjectMessage(GameMessages.PortalState, 1, 0, Index));
        }

        Advance();
    }

    protected override float Duration() => Path()?.Duration(Core.Anim2) ?? -1;

    protected override void GotoEnd()
    {
        if (IsRunning)
        {
            Stop();
        }

        if (Path() is { } path && Core.Anim2 >= 0 && Core.Anim2 < path.Sequences.Count)
        {
            Core.AnimationTick = (float)(path.Duration(Core.Anim2) * 20.0);
        }
    }

    private PathElement? Path() => Core.Anim0 == -1 ? null : World.AttachWorld().Path(State.PathResource, Core.Anim0);
}

/// <summary>
/// <c>prefab</c> (GameClasses.dll 1006A710, 1006A4F0, 1006A470): a path object that brings the objects
/// of another world file (PREFAB) where it stands, their names prefixed with its index and "_"; its
/// MAINENTITY gets the MAINENTITY_* keys and, with every object it brought that has no parent, hangs
/// on the prefab. Impulses and 0x100B go to the main object when there is one.
/// </summary>
public sealed class PrefabObject : EnginePathObject
{
    private readonly List<RegistryNode> _mainKeys = [];
    private string? _prefab;
    private string? _mainEntity;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "PREFAB":
                _prefab = node.Value.Trim();
                return true;
            case "MAINENTITY":
                _mainEntity = node.Value.Trim();
                return true;
        }

        if (key.StartsWith("MAINENTITY_", StringComparison.Ordinal))
        {
            var copy = new RegistryNode(key[11..], node.Value);
            foreach (var child in node.Children)
            {
                copy.Add(child);
            }

            _mainKeys.Add(copy);
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (string.IsNullOrEmpty(_prefab))
        {
            return;
        }

        var prefix = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Index}_");
        World.SpawnWorld(_prefab, World.WorldMatrix(Index), prefix);
        if (!string.IsNullOrEmpty(_mainEntity))
        {
            _mainEntity = prefix + ServerWorld.NameKey(_mainEntity);
            if (World.FindRandom(_mainEntity) is { } main)
            {
                foreach (var key in _mainKeys)
                {
                    ServerWorld.EvalKey(main, key);
                }

                World.SetParent(main.Index, Index);
            }
        }

        for (var index = Index + 1; World[index] is { } brought; index++)
        {
            if (brought.Core.Parent == 0)
            {
                World.SetParent(index, Index);
            }
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code is ObjectMessages.Impulse or GameMessages.WaitSpawn && !string.IsNullOrEmpty(_mainEntity) && World.FindRandom(_mainEntity) is { } main)
        {
            return World.Send(main.Index, message);
        }

        return base.OnMessage(message);
    }
}
