using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Worlds;

namespace Reclave.Game.Client;

/// <summary>
/// The attach family on the client (statics 4, 6 and 9: GameClasses.dll 10019EE0 / 1001C600,
/// 10019F70 / 1001C7D0, 10017F20): no time machine of its own — the object is where its matrix
/// function puts it at the tick and fraction, from what the server sent. At the update's tick it
/// moves the copy (its children follow); a frame draws it, uninterpolated, at tick + fraction. A new
/// family state clears the matrix cache.
/// </summary>
public sealed class AttachClient(AttachKind kind) : ClientClass<AttachState>
{
    /// <summary>The matrix function of the class.</summary>
    public AttachKind Kind => kind;

    public override void OnCreate(ClientObject obj, ClientWorld world) => Data(obj).Seen = StateOf(obj);

    public override void OnUpdated(ClientObject obj, ClientWorld world)
    {
        var data = Data(obj);
        if (StateOf(obj) != data.Seen)
        {
            data.Seen = StateOf(obj);
            data.Cache.Reset();
        }
    }

    public override bool TryPlace(ClientObject obj, ClientWorld world, out Matrix4x4 matrix)
    {
        var attach = world.AttachWorld();
        var view = View(obj);
        matrix = AttachMotion.Cached(attach, view, AttachMotion.Time(attach, view, world.ServerTick), world.ServerTick, 0);
        return true;
    }

    /// <summary>A gamephysics object is moved by the server, so the prediction puts it where it will be.</summary>
    public override bool ArrangesForPrediction(ClientObject obj) => (obj.Core.Flags & AttachFlags.GamePhysics) != 0 && obj.Core.Parent == 0;

    /// <summary>
    /// The platform of a predicted frame (docs/architecture.md §Физика): the server moves its objects
    /// after the players, so a frame taken at <paramref name="tick"/> meets the platform where its
    /// path had it a tick before — a pushing one with the velocities of that last step (100195B0
    /// moves it by MoveToWorld, and what stands on it rides), another without any (it is only put
    /// there). Only while the path agrees with the server's matrix at the update's tick (0.01) — a
    /// platform held elsewhere, one that ran into something, stays where the server has it.
    /// </summary>
    public override bool PlaceForPrediction(ClientObject obj, ClientWorld world, int tick, out Matrix4x4 local, out Motion motion)
    {
        local = default;
        motion = default;
        var attach = world.AttachWorld();
        var view = View(obj);
        if (!AttachMotion.Equal(MatrixAt(attach, view, world.ServerTick), obj.CoreMatrix, 0.01f))
        {
            return false;
        }

        local = MatrixAt(attach, view, tick - 1);
        motion = (obj.Core.Flags & AttachFlags.Pushing) != 0
            ? PhysicsWorld.MotionTo(MatrixAt(attach, view, tick - 2), local)
            : new Motion(Vector3.UnitX, 0, Vector3.Zero);
        return true;
    }

    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if ((obj.Core.Flags & AttachFlags.InvisibleWhenStopped) != 0 && (obj.Core.Flags & AttachFlags.Running) == 0)
        {
            return;
        }

        if (obj.Core.Model0 == 0 && obj.Core.Model1 == 0 && obj.Core.Model2 == 0)
        {
            return;
        }

        var attach = world.AttachWorld(predictLocalSiege: true);
        attach.TryGetObject(obj.Index, out var view);
        var now = world.ServerTick + world.Fraction;
        var time = AttachMotion.Time(attach, view, now);
        var matrix = AttachMotion.Cached(attach, view, time, now, 0);
        for (var slot = 0; slot < 3; slot++)
        {
            if (obj.Core.Model(slot) is var model and > 0)
            {
                sink.AddModel(model, matrix, Animation(obj, world, slot, world.Models.Find(world.Resources, model), time, now * TickTime.Seconds));
            }
        }
    }

    /// <summary>
    /// The state of a slot (10037A80, then 1001C7D0 for a path, 10019F70 for the rest of the family):
    /// anim0/1 are RESOURCEDATA and TYPE of a path; ANIMATTR0 by LIGHTINGMODE — the path time for 0,
    /// 0 for 1, 1 for 2. A path runs a model that takes its carrier's time (BSP, .xmd, Particles
    /// without <c>ct</c>; <see cref="IClientModel.TakesCarrierTime"/>) by <paramref name="pathTime"/>
    /// with COLORS3 whether it runs, anything else by <paramref name="clock"/> with COLORS3 ~m_Data[3];
    /// a model wanting its carrier's path gets the family's client data. The rest of the family runs
    /// every model by the path time, COLORS3 ~m_Data[3].
    /// </summary>
    public ModelAnimation Animation(ClientObject obj, ClientWorld world, int slot, IClientModel? model, float pathTime, float clock)
    {
        var state = ModelStates.Model(obj, world, slot, slot) with
        {
            Attribute0 = StateOf(obj).LightingMode switch
            {
                0 => pathTime,
                2 => 1,
                _ => 0,
            },
        };
        if (kind != AttachKind.Path)
        {
            return state with { Time0 = pathTime };
        }

        var carrierTime = model?.TakesCarrierTime == true;
        IModelPath? path = null;
        if (model?.WantsCarrierPath == true)
        {
            var data = Data(obj);
            data.Path ??= new CarrierPath();
            data.Path.Bind(world.AttachWorld(predictLocalSiege: true), View(obj), world.ServerTick + world.Fraction);
            path = data.Path;
        }
        return state with
        {
            Time0 = carrierTime ? pathTime : clock,
            Colors3 = carrierTime ? ((obj.Core.Flags & AttachFlags.Running) != 0 ? 1u : 0u) : state.Colors3,
            ClientData = path ?? state.ClientData,
        };
    }

    /// <summary>
    /// A client tick of the slots' instances: a path's (1001C600) at its matrix of the tick, each by
    /// the path time's ticks and whether it runs, or — a model not taking its carrier's time — by the
    /// world's tick and ~m_Data[3], 1 becoming 2 (the original's, meaning unknown); the rest of the
    /// family's as a <c>model</c>'s (10019EE0 → 10027CB0).
    /// </summary>
    public override void OnRefresh(ClientObject obj, ClientWorld world)
    {
        if (!ModelStates.HasInstances(obj))
        {
            return;
        }

        if (kind != AttachKind.Path)
        {
            ModelClient.RefreshSlots(obj, world);
            return;
        }

        var attach = world.AttachWorld();
        var view = View(obj);
        var tick = world.RefreshTick;
        var time = AttachMotion.Time(attach, view, tick);
        var matrix = AttachMotion.Cached(attach, view, time, tick, 0);
        for (var slot = 0; slot < 3; slot++)
        {
            if (obj.ModelInstance(slot) is not { } instance || !instance.NeedsRefresh(obj, world))
            {
                continue;
            }

            var model = world.Models.Find(world.Resources, obj.Core.Model(slot));
            ModelInstanceRefresh refresh;
            if (model is null || model.TakesCarrierTime)
            {
                refresh = new ModelInstanceRefresh(obj, world, (int)(time * 20), matrix, 1, (obj.Core.Flags & AttachFlags.Running) != 0 ? 1u : 0u);
            }
            else
            {
                var flags = ~(uint)obj.Core.Data3;
                refresh = new ModelInstanceRefresh(obj, world, tick, matrix, 1, flags == 1 ? 2 : flags);
            }

            instance.Refresh(refresh);
        }
    }

    /// <summary>The copy as the matrix functions see it.</summary>
    public AttachView View(ClientObject obj) => new(obj.Index, kind, obj.Core, StateOf(obj), obj.CoreMatrix);

    /// <summary>The frame matrix, including the local rider's still-unconfirmed look records.</summary>
    public static Matrix4x4 FrameMatrix(ClientObject obj, ClientWorld world)
    {
        var attach = world.AttachWorld(predictLocalSiege: true);
        attach.TryGetObject(obj.Index, out var view);
        var now = world.ServerTick + world.Fraction;
        return AttachMotion.Cached(attach, view, AttachMotion.Time(attach, view, now), now, 0);
    }

    public override bool OnCamera(ClientObject obj, ClientWorld world, out ClientCamera camera)
    {
        var found = CutscenePresentation.TryCamera(obj, world, out var matrix);
        camera = new ClientCamera(matrix, 90, 4096); return found;
    }

    public override bool TryCameraTarget(ClientObject obj, ClientWorld world, out Matrix4x4 matrix) => CutscenePresentation.TryCamera(obj, world, out matrix);

    /// <summary>The camera of the siege ridden by <paramref name="rider"/>, if one is replicated.</summary>
    public bool TryRiderCamera(ClientObject obj, ClientWorld world, int rider, out Matrix4x4 matrix)
    {
        var state = StateOf(obj);
        if (kind != AttachKind.Siege || state.SiegeRider != rider)
        {
            matrix = default;
            return false;
        }

        var camera = state.SiegeCamera > 0 ? state.SiegeCamera : obj.Index;
        matrix = world[camera] is { Class: AttachClient } cameraObject
            ? FrameMatrix(cameraObject, world)
            : world[camera]?.WorldMatrix ?? FrameMatrix(obj, world);
        return true;
    }

    /// <summary>The path time this siege gives one of its ENGINES.</summary>
    public float OwnerTime(ClientObject obj, float now) => kind == AttachKind.Siege ? StateOf(obj).SiegeEngineTime(now) : 0;

    /// <summary>The copy's cache.</summary>
    public static AttachCache CacheOf(ClientObject obj) => Data(obj).Cache;

    // The object's matrix at a whole tick.
    private static Matrix4x4 MatrixAt(IAttachWorld attach, in AttachView view, int tick) => AttachMotion.Cached(attach, view, AttachMotion.Time(attach, view, tick), tick, 0);

    private static ClientData Data(ClientObject obj) => obj.ClassData as ClientData ?? (ClientData)(obj.ClassData = new ClientData());

    private sealed class ClientData
    {
        public AttachCache Cache { get; } = new();

        public AttachState Seen { get; set; }

        public CarrierPath? Path { get; set; }
    }

    private sealed class CarrierPath : IModelPath
    {
        private IAttachWorld _world = null!;
        private AttachView _view;
        private float _now;
        public float Duration { get; private set; }
        public int KeyCount { get; private set; }
        public Box3 Bounds => AttachMotion.PathBox(_world, _view, _now, 32) ?? new Box3(_view.World.Translation, _view.World.Translation);

        public void Bind(IAttachWorld world, in AttachView view, float now)
        {
            _world = world; _view = view; _now = now;
            var element = view.Core.Anim0 != -1 ? world.Path(view.State.PathResource, view.Core.Anim0) : null;
            var sequence = view.Core.Anim2;
            Duration = element?.Duration(sequence) ?? -1;
            KeyCount = element is not null && sequence >= 0 && sequence < element.Sequences.Count ? element.Sequences[sequence].Count : 0;
        }

        public bool TryMatrix(float time, out Matrix4x4 matrix)
        {
            matrix = KeyCount == 0 ? Matrix4x4.Identity : AttachMotion.MatrixAt(_world, _view, time, _now, 0);
            return KeyCount > 0 && float.IsFinite(matrix.Translation.LengthSquared());
        }
    }
}

/// <summary>The client's world as the attach family's matrix functions see it.</summary>
public static class ClientAttachWorlds
{
    /// <summary>The world's view for <see cref="AttachMotion"/>, one per world.</summary>
    public static IAttachWorld AttachWorld(this ClientWorld world, bool predictLocalSiege = false)
    {
        var views = world.Service(static w => new AttachWorldViews(w));
        return predictLocalSiege ? views.Predicted : views.Regular;
    }

    private sealed class AttachWorldViews(ClientWorld world)
    {
        public IAttachWorld Regular { get; } = new ClientAttachWorld(world, false);

        public IAttachWorld Predicted { get; } = new ClientAttachWorld(world, true);
    }

    private sealed class ClientAttachWorld(ClientWorld world, bool predictLocalSiege) : IAttachWorld
    {
        private int _siegeTick = -1;
        private int _siegePlayer = -1;
        private bool _hasLocalSiege;

        public bool TryGetObject(int index, out AttachView view)
        {
            if (world[index] is not { } obj)
            {
                view = default;
                return false;
            }

            view = obj.Class is AttachClient attach
                ? new AttachView(index, attach.Kind, obj.Core, State(attach, obj), obj.CoreMatrix)
                : new AttachView(index, AttachKind.None, obj.Core, default, obj.CoreMatrix);
            return true;
        }

        public AttachCache? Cache(int index) => predictLocalSiege && HasLocalSiege()
            ? null
            : world[index] is { Class: AttachClient } obj ? AttachClient.CacheOf(obj) : null;

        // ReviewV4 #242 (#151): a drawn path object resolves its element on every frame, so
        // the answer is kept instead of cutting the resource name's strings anew - for the
        // current world's table only: one ClientWorld lives through every BeginWorld, and
        // the table may set a number later (ReviewV7 D7-2).
        private readonly PathElementCache _paths = new();

        public PathElement? Path(int resource, int element) =>
            world.Files is { } files ? _paths.Find(files, world.Resources, resource, element) : null;

        public float OwnerTime(int owner, int index, float now) =>
            world[owner] is { Class: AttachClient attach } obj ? attach.OwnerTime(obj, now) : 0;

        private AttachState State(AttachClient attach, ClientObject obj)
        {
            var state = attach.View(obj).State;
            if (!predictLocalSiege || attach.Kind != AttachKind.Siege || state.SiegeRider != world.PlayerObject)
            {
                return state;
            }

            for (var i = 0; i < world.Controls.Count; i++)
            {
                var record = world.Controls[i];
                if (record.Type != ControlType.Look || record.Size != 6)
                {
                    continue;
                }

                var look = record.Int16Vector;
                state.SiegePitch = Math.Clamp(state.SiegePitch + (look.Y * 0.5f / 65536), -state.SiegeLimitY, state.SiegeLimitY);
                state.SiegeYaw = Math.Clamp(state.SiegeYaw + (look.Z * 0.5f / 65536), -state.SiegeLimitX, state.SiegeLimitX);
            }

            return state;
        }

        private bool HasLocalSiege()
        {
            if (_siegeTick == world.ServerTick && _siegePlayer == world.PlayerObject)
            {
                return _hasLocalSiege;
            }

            _siegeTick = world.ServerTick;
            _siegePlayer = world.PlayerObject;
            _hasLocalSiege = false;
            foreach (var obj in world.Objects)
            {
                if (obj.Class is AttachClient { Kind: AttachKind.Siege } attach
                    && attach.View(obj).State.SiegeRider == world.PlayerObject)
                {
                    _hasLocalSiege = true;
                    break;
                }
            }

            return _hasLocalSiege;
        }
    }
}
