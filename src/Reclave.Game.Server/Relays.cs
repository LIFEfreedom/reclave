using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>
/// <c>system</c> (GameClasses.dll 10029AF0): passes model changes (0x35), impulses and spawn waits
/// (0x100B) on to its children as they are, first child first; a child removed by the message cuts
/// the chain.
/// </summary>
public sealed class SystemObject : ServerObject
{
    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code is not (ObjectMessages.SetModel or ObjectMessages.Impulse or GameMessages.WaitSpawn))
        {
            return base.OnMessage(message);
        }

        for (var child = FirstChild; child != 0 && World[child] is not null; child = World[child]?.NextSibling ?? 0)
        {
            World.Send(child, message);
        }

        return 1;
    }
}

/// <summary>
/// <c>messagepipe</c> (GameClasses.dll 10067A00, 10067AC0, 10067C70, 10067DE0): passes every message
/// on to one of its TARGETS objects — in turn (TYPE sequential) or at random — skipping those that
/// said they are busy (0x5000 from the target). The targets are the objects with those names when
/// the world spawned. The pipe itself also handles the message as any object does.
/// </summary>
public sealed class MessagePipeObject : ServerObject
{
    private readonly List<string> _names = [];
    private readonly List<int> _targets = [];
    private readonly List<bool> _busy = [];
    private int _type;
    private int _cursor;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer); writer.Write(_cursor); writer.Write(_targets.Count);
        for (var i = 0; i < _targets.Count; i++) { writer.Write(_targets[i]); writer.Write(_busy[i]); }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "TYPE":
                _type = TranslateInt(node.Value, ["SEQUENTIAL", "RANDOM"]);
                return true;
            case "TARGETS":
                _names.AddRange(node.Value.Split([',', ';', ' ']).Select(World.Name));
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        foreach (var name in _names)
        {
            foreach (var target in World.FindAll(name))
            {
                _targets.Add(target.Index);
                _busy.Add(false);
            }
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == GameMessages.PipeState)
        {
            var at = _targets.IndexOf(message.Sender);
            if (at >= 0)
            {
                _busy[at] = (byte)message.Param0 != 0;
            }
            else
            {
                World.Log?.Invoke("WARNING: (CWObject_MessagePipe::OnMessage) Received a SetState message from an unknown sender");
            }

            return 1;
        }

        if (_targets.Count > 0)
        {
            var target = _type switch
            {
                0 => NextInTurn(),
                1 => AtRandom(),
                _ => 0,
            };
            World.Send(target, message);
        }

        return base.OnMessage(message);
    }

    // TranslateInt (GameClasses.dll 100091DA): a number as it is, otherwise the name's place or −1.
    private static int TranslateInt(string value, string[] names)
    {
        var token = value.Trim().Split(' ')[0].ToUpperInvariant();
        if (token.Length > 0 && (char.IsAsciiDigit(token[0]) || token.StartsWith("0X", StringComparison.Ordinal)))
        {
            return KeyFlags.Number(token);
        }

        return Array.IndexOf(names, token);
    }

    // The next free target in turn; when all are busy the last one looked at gets it anyway.
    private int NextInTurn()
    {
        var target = 0;
        for (var tries = 0; tries < _targets.Count; tries++)
        {
            while (_cursor >= _targets.Count)
            {
                _cursor -= _targets.Count;
            }

            target = _targets[_cursor];
            var busy = _busy[_cursor];
            _cursor++;
            if (!busy)
            {
                return target;
            }
        }

        World.Log?.Invoke("WARNING: (CWObject_MessagePipe::OnMessage) All targets was blocked. Message lost");
        return target;
    }

    // A random free target among the first 255; none — the message is lost.
    private int AtRandom()
    {
        var free = new List<int>();
        for (var i = 0; i < Math.Min(_targets.Count, 255); i++)
        {
            if (!_busy[i])
            {
                free.Add(_targets[i]);
            }
        }

        if (free.Count == 0)
        {
            World.Log?.Invoke("WARNING: (CWObject_MessagePipe::OnMessage) All targets was blocked. Message lost");
            return 0;
        }

        return free[World.Random(free.Count)];
    }
}

/// <summary>
/// <c>messagebranch</c> (GameClasses.dll 10067440, 10067620): impulse N sends its MSG_IMPULSEn text
/// message with the impulse's sender as activator; N from 1.
/// </summary>
public sealed class MessageBranchObject : ServerObject
{
    private readonly List<SimpleMessage?> _branches = [];

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (!key.StartsWith("MSG_IMPULSE", StringComparison.Ordinal))
        {
            return base.OnEvalKey(key, node);
        }

        var branch = KeyFlags.Number(key[11..]);
        if (branch > 0)
        {
            while (_branches.Count <= branch)
            {
                _branches.Add(null);
            }

            _branches[branch] = SimpleMessage.Parse(node.Value, World.NamePrefix);
        }

        return true;
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        foreach (var branch in _branches)
        {
            branch?.SendPrecache(World, Index);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == ObjectMessages.Impulse && message.Param0 > 0 && message.Param0 < _branches.Count)
        {
            _branches[message.Param0]?.Send(World, Index, message.Sender);
            return 1;
        }

        return base.OnMessage(message);
    }
}

/// <summary>
/// <c>teleportcontroller</c> (GameClasses.dll 1006AA70): 0x5001 moves the object named in the
/// message's text a unit above a free spot — one of its children at random, sending that child
/// impulse 1, or its own place when it has none. A spot is free when a character's box, 26 × 26 × 64
/// centred there (the offset the engine gives it does not count without OFFSET), touches nothing.
/// </summary>
public sealed class TeleportControllerObject : ServerObject
{
    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code != GameMessages.TeleportTo)
        {
            return base.OnMessage(message);
        }

        // The engine compares the text with its own "", "$activator" and "$player" by pointer, so
        // a level's text is always a plain name.
        if (message.Data is not string { Length: > 0 } name)
        {
            return 1;
        }

        var found = World.FindAll(name);
        if (found.Count == 0)
        {
            return 0;
        }

        var subject = found[World.Random(found.Count)].Index;
        var children = new List<int>();
        for (var child = FirstChild; child != 0 && World[child] is not null; child = World[child]!.NextSibling)
        {
            children.Add(child);
        }

        if (children.Count == 0)
        {
            var here = Raised(Index);
            if (IsFree(here))
            {
                World.Physics.PlaceAt(subject, here.Translation);
            }

            return 1;
        }

        var tried = new bool[children.Count];
        for (var attempt = 0; attempt < children.Count; attempt++)
        {
            var pick = World.Random(children.Count);
            if (tried[pick])
            {
                pick = Array.IndexOf(tried, false);
            }

            tried[pick] = true;
            var spot = Raised(children[pick]);
            if (IsFree(spot))
            {
                World.Physics.PlaceAt(subject, spot.Translation);
                World.Send(children[pick], new ObjectMessage(ObjectMessages.Impulse, 1, 0, Index));
                return 1;
            }
        }

        return 1;
    }

    private Matrix4x4 Raised(int index)
    {
        var matrix = World.WorldMatrix(index);
        matrix.M43 += 1;
        return matrix;
    }

    // Nothing touches a character's box at the spot (the subject counts too).
    private bool IsFree(in Matrix4x4 spot)
    {
        var box = PhysicsState.Default;
        box.SetPrimitive(PrimitiveType.Box, new Vector3(13, 13, 32), new Vector3(0, 0, 32));
        box.Collision = CollisionFlags.Character;
        box.Intersection = CollisionFlags.Character;
        box.MediumMask |= Formats.Surfaces.MediumFlags.PlayerSolid;
        var selection = World.Physics.PushEmptySelection();
        try
        {
            World.Physics.SelectIntersecting(selection, spot, box);
            return World.Physics.GetSelection(selection).Count == 0;
        }
        finally
        {
            World.Physics.PopSelection();
        }
    }
}

/// <summary>
/// <c>objanim</c> (CWObject_ObjAnim, GameClasses.dll 10068220, 10068410, 10068250, 100686C0): a model
/// that runs a little script of ACTIONn keys, in the order of n: <c>msg NAME V</c>, <c>impulse NAME
/// V</c>, <c>wait impulse V</c>, <c>wait time T</c>, <c>wait</c>, <c>goto K</c> (K is a place in the
/// sorted list), <c>sound NAME</c>, <c>startsound NAME</c>, <c>stopsound</c>, <c>if impulse V</c>,
/// <c>ifnot impulse V</c>, <c>reset</c>. An impulse it gets counts for three ticks; it keeps four.
/// </summary>
public sealed class ObjAnimObject : ModelObject
{
    private const int MaxImpulses = 4;

    private readonly List<(int Number, string Command, string Argument, float Value)> _actions = [];
    private readonly List<(int Value, int Tick)> _impulses = [];
    private int _next;
    private int _wait;
    private int _awaited = -1;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_next); writer.Write(_wait); writer.Write(_awaited);
        // ReviewV4 #248 (W4-3 rest): pending impulses decide `if impulse` branches,
        // so they are simulation state like the cursor above.
        writer.Write(_impulses.Count);
        foreach (var impulse in _impulses) { writer.Write(impulse.Value); writer.Write(impulse.Tick); }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (!key.StartsWith("ACTION", StringComparison.Ordinal))
        {
            return base.OnEvalKey(key, node);
        }

        var number = KeyFlags.Number(key[6..]);
        var fields = node.Value.ToLowerInvariant().Split(' ');
        var command = fields.Length > 0 ? fields[0] : "";
        var argument = fields.Length > 1 ? fields[1] : "";
        var value = fields.Length > 2 ? ObjectPlacement.ParseFloat(fields[2]) : 0;
        var at = _actions.FindLastIndex(action => action.Number <= number) + 1;
        _actions.Insert(at, (number, command, argument, value));
        return true;
    }

    /// <summary>
    /// Eam4 (owner, 2026-11-29): the two bridge scripts differ in one value — liftscript1 resets its
    /// path (<c>impulse path1 -1</c>: the bridge jumps home and slides out again empty), liftscript2
    /// plays it backwards (<c>-2</c>). Both now slide home smoothly, as liftscript2.
    /// </summary>
    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (Name != "LIFTSCRIPT1" || !World.WorldName.Equals("Eam4", StringComparison.OrdinalIgnoreCase)) { return; }
        var at = _actions.FindIndex(action => action is { Number: 6, Command: "impulse", Argument: "path1", Value: -1 });
        if (at >= 0) { _actions[at] = _actions[at] with { Value = -2 }; }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == ObjectMessages.Impulse)
        {
            if (_wait == -1 && _awaited == message.Param0)
            {
                _wait = 0;
                _awaited = -1;
            }

            var value = message.Param0;
            var at = _impulses.FindIndex(impulse => impulse.Value == value);
            if (_impulses.Count >= MaxImpulses)
            {
                World.Log?.Invoke("(CWObject_ObjAnim::OnMessage) Too many different impulses");
            }
            else if (at >= 0)
            {
                _impulses[at] = (message.Param0, World.Tick);
            }
            else
            {
                _impulses.Add((message.Param0, World.Tick));
            }
        }

        return base.OnMessage(message);
    }

    protected override void OnRefresh()
    {
        ForgetOldImpulses();
        if (_wait == 0)
        {
            Run();
        }
        else if (_wait != -1)
        {
            _wait--;
        }
    }

    // Impulses older than two ticks go; the engine copies the next entry over the old one instead of
    // shifting, so with three or more a later one can be lost.
    private void ForgetOldImpulses()
    {
        var now = World.Tick;
        for (var i = 0; i < _impulses.Count; i++)
        {
            if (_impulses[i].Tick >= now - 2)
            {
                continue;
            }

            if (i < _impulses.Count - 1)
            {
                _impulses[i] = _impulses[i + 1];
            }

            _impulses.RemoveAt(_impulses.Count - 1);
            i--;
        }
    }

    // Runs actions until a wait; a goto loop without one would hang the engine, the remake stops it.
    private void Run()
    {
        for (var steps = 0; _next < _actions.Count; steps++)
        {
            if (steps == 10_000)
            {
                World.Log?.Invoke($"(CWObject_ObjAnim::OnRefresh) {this}: actions loop without a wait.");
                return;
            }

            var (_, command, argument, value) = _actions[_next];
            switch (command)
            {
                case "msg":
                    World.Send(argument, new ObjectMessage(GameMessages.ScriptedAnimation, (int)value));
                    _next++;
                    break;
                case "impulse":
                    World.Send(argument, new ObjectMessage(ObjectMessages.Impulse, (int)value));
                    _next++;
                    break;
                case "wait":
                    _next++;
                    if (argument == "impulse")
                    {
                        _awaited = (int)value;
                        _wait = -1;
                    }
                    else if (argument == "time")
                    {
                        _wait = (int)(value * (double)TickTime.PerSecond);
                    }

                    return;
                case "goto":
                    _next = KeyFlags.Number(argument);
                    break;
                case "sound":
                    World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(argument));
                    _next++;
                    break;
                case "startsound":
                    Core.Sound0 = (ushort)World.SoundNumber(argument);
                    _next++;
                    break;
                case "stopsound":
                    Core.Sound0 = 0;
                    _next++;
                    break;
                case "if":
                case "ifnot":
                    _next++;
                    var present = argument == "impulse" && _impulses.Exists(impulse => impulse.Value == (double)value);
                    var run = argument == "impulse" && (command == "if" ? present : !present);
                    if (!run)
                    {
                        _next++;
                    }

                    break;
                case "reset":
                    _next = 0;
                    _wait = -1;
                    _awaited = -1;
                    break;
                default:
                    _next++;
                    break;
            }
        }
    }
}
