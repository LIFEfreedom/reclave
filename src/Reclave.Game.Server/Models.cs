using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>
/// Model slots and the physics a model gives (CWObject_Model, GameClasses.dll 10027940, 10027900,
/// 10029B60, 1002B120): a BSP model in a slot becomes the object's MODEL primitive — PHYSMODEL +
/// PHYSOBJECT, turning with it — unless something already stands there.
/// </summary>
public static class ModelKeys
{
    /// <summary>
    /// The model keys (10027940): BSPMODELINDEX n puts <c>$WORLD:n</c> in slot 0 (with its physics),
    /// or only makes it the primitive when slot 0 is taken; PHYSMODEL makes a BSP the primitive;
    /// MODEL, MODEL0…2 fill slots, SOUND, SOUND0, SOUND1 the sound slots.
    /// </summary>
    public static bool Evaluate(ServerObject obj, string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        var world = obj.World;
        switch (key)
        {
            case "BSPMODELINDEX":
                var brush = world.Resources.WorldModel(KeyFlags.Number(value));
                if (obj.Core.Model0 != 0)
                {
                    SetPhysics(obj, brush, PhysicsFlags.Rotation | PhysicsFlags.Pusher, warn: true);
                }
                else
                {
                    SetModel(obj, 0, brush, physics: true);
                }

                return true;
            case "PHYSMODEL":
                SetPhysics(obj, value.Length == 0 ? 0 : world.Resources.GetOrAdd("BSP:" + value), PhysicsFlags.Pusher, warn: true);
                return true;
            case "MODEL":
            case "MODEL0":
                SetModel(obj, 0, ModelNumber(world, value), physics: true);
                return true;
            case "MODEL1":
                SetModel(obj, 1, ModelNumber(world, value), physics: true);
                return true;
            case "MODEL2":
                SetModel(obj, 2, ModelNumber(world, value), physics: true);
                return true;
            case "SOUND":
            case "SOUND0":
                obj.Core.Sound0 = (ushort)world.SoundNumber(value);
                return true;
            case "SOUND1":
                obj.Core.Sound1 = (ushort)world.SoundNumber(value);
                return true;
            default:
                return false;
        }
    }

    /// <summary>A model by its MODEL value, 0 for none.</summary>
    public static int ModelNumber(ServerWorld world, string name) => name.Length == 0 ? 0 : world.Resources.Model(name);

    /// <summary>Whether a world resource is a model with physics: a BSP model that exists.</summary>
    public static bool IsPhysical(ServerWorld world, int model) =>
        model > 0 && model < world.Resources.Count && world.Resources.ClassOf(model) == ResourceClass.Bsp && world.Files.GetBsp(world.Resources.NameOf(model)) is not null;

    /// <summary>
    /// Fills a model slot (Model_Set, 10029B60); with <paramref name="physics"/> a physical model
    /// becomes the primitive (<see cref="SetPhysics"/> with PUSHER).
    /// </summary>
    public static void SetModel(ServerObject obj, int slot, int model, bool physics)
    {
        obj.Core.SetModel(slot, model);
        if (physics && model != 0 && IsPhysical(obj.World, model))
        {
            SetPhysics(obj, model, PhysicsFlags.Pusher, warn: true);
        }
    }

    /// <summary>
    /// Makes a model the object's primitive (Model_SetPhys, 1002B120): MODEL, the flags plus ROTATION,
    /// OBJECT_FLAGS <paramref name="collision"/> (PHYSMODEL + PHYSOBJECT by default), the rest of the
    /// state kept; where it does not fit it silently stays as it was. A model without physics is
    /// refused (with a warning when asked).
    /// </summary>
    public static void SetPhysics(ServerObject obj, int model, PhysicsFlags flags, bool warn, CollisionFlags collision = CollisionFlags.PhysModel | CollisionFlags.PhysObject)
    {
        if (!IsPhysical(obj.World, model))
        {
            if (warn)
            {
                obj.World.Log?.Invoke($"(CWObject_Model::Model_SetPhys) {obj}: Model was not a physics-model.");
            }

            return;
        }

        var state = obj.Core.Physics;
        state.SetPrimitive(PrimitiveType.Model, Vector3.Zero, model: model);
        state.Flags = flags | PhysicsFlags.Rotation;
        state.Collision = collision;
        obj.World.Physics.SetPhysics(obj.Index, state);
    }

    /// <summary>The object loses its primitive (a state with no primitive, the rest kept).</summary>
    public static void ClearPhysics(ServerObject obj)
    {
        var state = obj.Core.Physics;
        state.Primitive = PrimitiveType.None;
        obj.World.Physics.SetPhysics(obj.Index, state);
    }
}

/// <summary>
/// <c>static</c> (GameClasses.dll 100285E0, 10028CE0, 10028C00, 10028D10): level geometry that is an
/// object, solid by its BSP; WAITSPAWN hides it without physics until 0x100B. LIGHTINGMODE goes to
/// Anim1. SOUND (as SOUND0) and SOUND1 loop once it appears: the engine reads them and never puts
/// them in the sound slots (Р15).
/// </summary>
public sealed class StaticObject : ServerObject
{
    private bool _waitSpawn;
    // После WAITSPAWN контекст префаба уже снят: ссылки разрешаются при чтении ключей.
    private int _brushModel = -1;
    private int _physicsModel = -1;
    private readonly int[] _models = [-1, -1, -1];
    private string? _sound0;
    private string? _sound1;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "WAITSPAWN":
                _waitSpawn = KeyFlags.Number(value) != 0;
                return true;
            case "BSPMODELINDEX":
                var brushIndex = KeyFlags.Number(value);
                _brushModel = brushIndex < 0 ? -1 : World.Resources.WorldModel(brushIndex);
                return true;
            case "PHYSMODEL":
                _physicsModel = value.Length == 0 ? -1 : World.Resources.GetOrAdd("BSP:" + value);
                return true;
            case "MODEL":
            case "MODEL0":
                _models[0] = ModelKeys.ModelNumber(World, value);
                return true;
            case "MODEL1":
                _models[1] = ModelKeys.ModelNumber(World, value);
                return true;
            case "MODEL2":
                _models[2] = ModelKeys.ModelNumber(World, value);
                return true;
            case "SOUND":
            case "SOUND0":
                _sound0 = value;
                return true;
            case "SOUND1":
                _sound1 = value;
                return true;
            case "LIGHTINGMODE":
                Core.Anim1 = (short)KeyFlags.Number(value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (_waitSpawn)
        {
            Core.Flags |= ObjectFlags.Invisible;
        }
        else
        {
            Appear();
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case GameMessages.WaitSpawn:
                if (!_waitSpawn)
                {
                    return 0;
                }

                _waitSpawn = false;
                Appear();
                return 1;
            case GameMessages.ModelParameter:
                Core.Data3 = ~message.Param0;
                return 1;
            default:
                return base.OnMessage(message);
        }
    }

    // 10028C00: the brush with its physics, the physics model, the models and sounds; visible.
    private void Appear()
    {
        if (_brushModel >= 0)
        {
            if (Core.Model0 != 0)
            {
                ModelKeys.SetPhysics(this, _brushModel, PhysicsFlags.Rotation | PhysicsFlags.Pusher, warn: true);
            }
            else
            {
                ModelKeys.SetModel(this, 0, _brushModel, physics: true);
            }
        }

        if (_physicsModel >= 0)
        {
            ModelKeys.SetPhysics(this, _physicsModel, PhysicsFlags.Pusher, warn: true);
        }

        for (var slot = 0; slot < 3; slot++)
        {
            if (_models[slot] >= 0)
            {
                ModelKeys.SetModel(this, slot, _models[slot], physics: true);
            }
        }

        Core.Sound0 = (ushort)World.SoundNumber(_sound0);
        Core.Sound1 = (ushort)World.SoundNumber(_sound1);
        Core.Flags &= ~ObjectFlags.Invisible;
        World.Physics.Relink(Index);
    }
}

/// <summary>
/// <c>mergedsolid</c> (GameClasses.dll 10022050, 10022180, 100222C0): an intact wall drawn as one
/// brush, without physics, whose pieces — its unnamed family children — wait hidden (INVISIBLE +
/// NOREFRESH) until an impulse or 0x100B shows them and takes the wall's model away. Every impulse,
/// 0x100B, 0x35 and 0x1012 goes on to the children.
/// </summary>
public sealed class MergedSolidObject : ServerObject
{
    private bool _hiding;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "BSPMODELINDEX":
                Core.SetModel(0, World.Resources.WorldModel(KeyFlags.Number(node.Value)));
                return true;
            case "LIGHTINGMODE":
                Core.Anim1 = (short)KeyFlags.Number(node.Value);
                return true;
            default:
                return ModelKeys.Evaluate(this, key, node) || base.OnEvalKey(key, node);
        }
    }

    protected override void OnSpawnWorldLate()
    {
        foreach (var piece in Pieces())
        {
            piece.Core.Flags |= ObjectFlags.Invisible | ObjectFlags.NoRefresh;
            World.Physics.Relink(piece.Index);
        }

        _hiding = true;
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case ObjectMessages.Impulse:
            case GameMessages.WaitSpawn:
                if (_hiding)
                {
                    foreach (var piece in Pieces())
                    {
                        piece.Core.Flags &= ~(ObjectFlags.Invisible | ObjectFlags.NoRefresh);
                        World.Physics.Relink(piece.Index);
                    }

                    Core.Model0 = 0;
                    _hiding = false;
                }

                goto case ObjectMessages.SetModel;
            case ObjectMessages.SetModel:
            case GameMessages.ModelParameter:
                if (message.Code == ObjectMessages.SetModel && World.PlayerOfObject(message.Param1) is { } viewer && !ShowFor(viewer, message))
                {
                    return 1;
                }

                foreach (var child in Children())
                {
                    World.Send(child, message);
                }

                return 1;
            default:
                return base.OnMessage(message);
        }
    }

    // Remake (decisions.md 54): a model change a player's character brings — the trigger it walked
    // into sends it with that character as the activator (Param1, SimpleMessage.Build) — is that
    // player's view only. Wilderness_II's triggers #419, #420, #421 and #502 swap the forest rings
    // tiles and tiles_2 so the original's one hero sees only the ring round him; in coop the ring
    // went for everyone, and a partner by the start stood in an empty field. An empty model hides the children for the viewer's client alone (the
    // flags «object × client»), and the world keeps its models; a named one shows them to the viewer
    // again and still goes on to the children as before. Answers whether the message goes on.
    private bool ShowFor(Player viewer, in ObjectMessage message)
    {
        var shown = message.Data is string { Length: > 0 };
        foreach (var child in Children())
        {
            var flags = viewer.FlagsOf(child);
            viewer.SetFlagsOf(child, shown ? flags & ~ObjectFlags.Invisible : flags | ObjectFlags.Invisible);
        }

        return shown;
    }

    // The pieces (100221A0): unnamed family children that do not wait for a spawn of their own.
    private List<AttachObject> Pieces() =>
        [.. Children().Select(child => World[child]).OfType<AttachObject>().Where(piece => piece.Name is null && (piece.Options & AttachOptions.WaitSpawn) == 0)];

    private List<int> Children()
    {
        var children = new List<int>();
        for (var child = FirstChild; child != 0 && World[child] is { } obj; child = obj.NextSibling)
        {
            children.Add(child);
        }

        return children;
    }
}

/// <summary>
/// <c>model_toggle</c> (GameClasses.dll 1005EBC0, 1005EA20): impulse N switches slot 0 to the model
/// IMPULSE&lt;N&gt; names — "bspmodel" back to its own brush and its physics, none to nothing.
/// </summary>
public sealed class ModelToggleObject : ServerObject
{
    private readonly Dictionary<int, int> _models = [];
    private int _brush;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key.StartsWith("IMPULSE", StringComparison.Ordinal) && key.Length > 7)
        {
            var name = node.Value.Trim();
            _models[KeyFlags.Number(key[7..])] = name.Length == 0 ? 0 : name.Equals("bspmodel", StringComparison.OrdinalIgnoreCase) ? -1 : World.Resources.Model(name);
            return true;
        }

        if (key == "ROTATE")
        {
            if (KeyFlags.Number(node.Value) != 0)
            {
                Core.Flags |= (ObjectFlags)0x100;
            }

            return true;
        }

        var known = ModelKeys.Evaluate(this, key, node) || base.OnEvalKey(key, node);
        if (key == "BSPMODELINDEX")
        {
            _brush = Core.Model0;
        }

        return known;
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code != ObjectMessages.Impulse || !_models.TryGetValue(message.Param0, out var model))
        {
            return base.OnMessage(message);
        }

        ModelKeys.ClearPhysics(this);
        if (model == -1)
        {
            Core.Model0 = (ushort)_brush;
            ModelKeys.SetPhysics(this, _brush, PhysicsFlags.Rotation | PhysicsFlags.Pusher, warn: true);
        }
        else
        {
            ModelKeys.SetModel(this, 0, model, physics: true);
        }

        return 1;
    }
}

/// <summary>
/// <c>sound</c> (GameClasses.dll 1002E1D0, 10027DD0, 10028460, 10029C70): SOUND / SOUND0 / SOUND1
/// loop where the object stands; RANDOMSOUND0…2_SOUND play once now and then — the first time within
/// MAXTIME seconds, then every MINTIME to MAXTIME (30 and 60 without the keys). WAITSPAWN keeps it
/// quiet until 0x100B.
/// </summary>
public sealed class SoundObject : ServerObject
{
    private readonly int[] _sounds = new int[3];
    private readonly int[] _max = [1200, 1200, 1200];
    private readonly int[] _min = [600, 600, 600];
    private readonly int[] _next = new int[3];
    private int _loop0;
    private int _loop1;
    private bool _waitSpawn;

    public SoundObject()
    {
        Core.Flags |= ObjectFlags.Invisible | ObjectFlags.NoRefresh;
    }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        foreach (var next in _next) { writer.Write(next); }
        writer.Write(_loop0); writer.Write(_loop1); writer.Write(_waitSpawn);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        if (key.Length > 12 && key.StartsWith("RANDOMSOUND", StringComparison.Ordinal) && key[11] is >= '0' and <= '2')
        {
            var n = key[11] - '0';
            switch (key[12..])
            {
                case "_SOUND":
                    _sounds[n] = World.SoundNumber(value);
                    return true;
                case "_MAXTIME":
                    _max[n] = (int)(long)(ObjectPlacement.ParseFloat(value) * 20.0);
                    return true;
                case "_MINTIME":
                    _min[n] = (int)(long)(ObjectPlacement.ParseFloat(value) * 20.0);
                    return true;
            }
        }

        switch (key)
        {
            case "SOUND":
            case "SOUND0":
                _loop0 = World.SoundNumber(value);
                return true;
            case "SOUND1":
                _loop1 = World.SoundNumber(value);
                return true;
            case "WAITSPAWN":
                _waitSpawn = KeyFlags.Number(value) != 0;
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (!_waitSpawn)
        {
            Appear();
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == GameMessages.WaitSpawn && _waitSpawn)
        {
            Appear();
            return 1;
        }

        return base.OnMessage(message);
    }

    protected override void OnRefresh()
    {
        for (var n = 0; n < 3; n++)
        {
            if (_sounds[n] != 0 && World.Tick >= _next[n])
            {
                World.PlaySound(World.WorldMatrix(Index).Translation, _sounds[n]);
                _next[n] = (int)(long)(_min[n] + World.Tick + (World.RandomFraction() * (_max[n] - _min[n])));
            }
        }
    }

    // 10028460: the random sounds get their first time, the loops their slots; refreshes run only
    // for random sounds.
    private void Appear()
    {
        _waitSpawn = false;
        var random = false;
        for (var n = 0; n < 3; n++)
        {
            if (_sounds[n] == 0)
            {
                continue;
            }

            _min[n] = Math.Max(_min[n], 1);
            _max[n] = Math.Max(_max[n], _min[n]);
            _next[n] = (int)(long)(World.Tick + (World.RandomFraction() * _max[n]) + 1.0);
            random = true;
        }

        Core.Sound0 = (ushort)_loop0;
        Core.Sound1 = (ushort)_loop1;
        if (random)
        {
            Core.Flags &= ~(ObjectFlags.Invisible | ObjectFlags.NoRefresh);
        }
        else if (_loop0 != 0 || _loop1 != 0)
        {
            Core.Flags &= ~ObjectFlags.Invisible;
        }
    }
}
