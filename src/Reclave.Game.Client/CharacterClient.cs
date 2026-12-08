using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine;
using Reclave.Formats.Sounds;
using Reclave.Game.Characters;
using Reclave.Protocol;

namespace Reclave.Game.Client;

/// <summary>
/// A character on the client (CWObject_Character's statics, GameClasses.dll; analysis/gameplay/
/// character.md §Клиент и сеть): its <see cref="CharacterState"/> arrives with the core. Once a tick
/// (static 4, 10134740 → 101330D0) it chooses the walk and lays out the channels itself, from the
/// heading the server sends in Anim1; a frame (static 6, 1015BB40) poses the skeleton between the
/// ticks and draws MODEL0 — MODEL1 and MODEL2 with the same pose unless RENDER_FIRST_ONLY — and the
/// items in hand. Nothing in noclip (a character waiting to appear, a hidden body) nor with
/// 0x2000000. The character the client plays is predicted (static 5, 10161A10) by the server's own
/// step on a copy, with its own animation and camera, and is drawn and looked from where the
/// prediction puts it (messages 32 and 36, 10154B20); close to the eye it is not drawn. The sounds of
/// its animations' events a client plays itself, once a tick, the played character's in the first
/// prediction of a frame only (<see cref="CharacterSounds"/>); its voice lines come from the server
/// (net message 0x23, static 8, 10155460).
/// </summary>
public sealed class CharacterClient : ClientClass<CharacterState>
{
    private const ObjectFlags Unseen = CharacterFlags.Noclip | (ObjectFlags)0x2000000;

    /// <summary>The camera mode of the client (control_cameramode, THIRDPERSON), one per world.</summary>
    public static CharacterCameraSettings CameraSettings(ClientWorld world) => world.Service(static _ => new CharacterCameraSettings());

    /// <summary>
    /// #30: refreshed outside the camera's PVS too — the refresh sounds the steps and swings of its
    /// animations (heard through a wall) and moves the played copy's camera; the original froze them.
    /// </summary>
    public override bool RefreshesOutOfView => true;

    public override void OnRefresh(ClientObject obj, ClientWorld world)
    {
        var view = View(obj, world);
        var state = StateOf(obj);
        var core = obj.Core;
        view.Animator.Receive(CharacterAnimator.HeadingOf(core.Anim1));
        var own = (core.Flags & ObjectFlags.HighPrecision) != 0;
        var velocity = own ? core.Velocity : obj.WorldMatrix.Translation - obj.PreviousWorldMatrix.Translation;
        var look = EngineAngles.FromMatrix(obj.WorldMatrix);

        // The character's own tick, as far behind the refreshed one as the server says.
        var clock = world.RefreshTick + CharacterStep.ClockOffsetOf(core);
        view.Animator.Tick(view.Source, ref core, ref state, new AnimationInput(clock, velocity, look, state.PlayerNumber >= 0), server: false);
        RefreshHeldItems(obj, world, view, clock);
        if (world.Prediction.Index == obj.Index)
        {
            return;
        }

        if (obj.Index == world.PlayerObject)
        {
            // Played but not predicted (NOPREDICT, under AI): the camera follows the server's copy.
            view.Camera.Tick(world.Physics, obj.Index, obj.Core, StateOf(obj), obj.WorldMatrix, CameraSettings(world));
        }

        // A tick of its own sounds once: the server writes the lag of the character's tick only when it
        // refreshes it, so a player's clock may stand for a tick or come back to one (a played copy
        // whose prediction is off has sounded its ticks ahead already).
        var output = clock > view.SoundClock ? world.Sound : null;
        if (clock > view.SoundClock) { view.Sounds.TickWater(output, world.Physics, core with { Velocity = velocity }, StateOf(obj), obj.WorldMatrix.Translation); }
        view.SoundClock = Math.Max(view.SoundClock, clock);
        view.Sounds.Tick(output, world.Resources, view.Source, view.Dialogue(world, StateOf(obj).Dialogue), obj.Core, StateOf(obj), view.Animator.Walk, clock, obj.WorldMatrix.Translation);
    }

    /// <summary>
    /// A net message of the server object (static 8, 10155460): a voice line (0x23) — the sound as an
    /// int16, spoken from the head (1014C150), cutting the line the character still speaks.
    /// </summary>
    [WireFormat]
    public override void OnNetMessage(ClientObject obj, ClientWorld world, ReadOnlySpan<byte> data)
    {
        if (data.Length == 22 && data[0] == 0x56) { HudPresentation.DamageEvent(world, data[1..]); }
        if (data.Length >= 3 && data[0] == 0x23)
        {
            var sound = (short)(data[1] | (data[2] << 8));
            var head = obj.WorldMatrix.Translation + new Vector3(0, 0, 2 * StateOf(obj).Height * 0.85000002f);
            world.Sound?.Speak(obj.Index, obj.Generation, sound, head);
        }
    }

    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        var view = View(obj, world);
        var (core, state, placement, animator, camera, fraction) = Seen(obj, world, view);
        if (obj.Index == world.PlayerObject)
        {
            var settings = CameraSettings(world);
            var aim = placement;
            aim.Translation += (core.Flags & CharacterFlags.Crouching) != 0 ? state.CameraCrouchHead : state.CameraStandHead;
            // При зуме луч следует за видимой камерой, включая переход и пружину головы.
            if (state.Zoom > 1) { aim = camera.View(world.Physics, obj.Index, core, placement, fraction, settings); }
            CharacterCrosshair.Render(world, obj.Index, core, state, aim, settings, sink);
        }
        if (core.Model0 == 0 || state.Opacity == 0 || (core.Flags & Unseen) != 0)
        {
            return;
        }

        // 1015BB40 by the character's own tick: not drawn for five ticks after it appeared with a
        // SPAWN_ANIM, and a body about to go fades over its last 160 ticks.
        var clock = world.Prediction.HasHead && world.Prediction.Index == obj.Index ? state.Clock : world.RefreshTick + CharacterStep.ClockOffsetOf(core);
        var dead = (core.Flags & CharacterFlags.Dead) != 0;
        if (!dead && state.LifeTick > 0 && clock - state.LifeTick <= 5)
        {
            return;
        }

        var alpha = (dead ? CorpseAlpha(state.LifeTick, clock) : 1) * (state.Opacity / 255f);
        var visible = obj.Index != world.PlayerObject || !TooClose(camera, state);

        // Ремейк: союзник-игрок за стеной виден зелёным силуэтом (тело и предметы в руках).
        var highlighted = !dead && sink.HighlightsOccluded && IsAlly(obj, world) && !InCutscene(world);
        if (highlighted) { sink.SetOccludedHighlight(AllyHighlight with { W = AllyHighlight.W * alpha }); }

        if (view.Pose is not { } pose)
        {
            if (visible)
            {
                sink.AddModel(core.Model0, placement, new ModelAnimation
                {
                    Time0 = world.AnimationTime(obj),
                    Colors0 = ((uint)Byte(alpha) << 24) | 0xFFFFFF,
                    Flags = core.Flags,
                    Slot = 0,
                    Instance = obj.ModelInstance(0),
                }, alpha);
            }
            if (highlighted) { sink.SetOccludedHighlight(Vector4.Zero); }
            if (!visible) { return; }
            RenderShadow(false);
            return;
        }

        // A stair the predicted copy climbed: the body rises on its spring (1013B170).
        placement.Translation += new Vector3(0, 0, camera.StepOffset(fraction));
        float? amplitude = world.Sound is { } output && output.TryGetAmplitude(obj.Index, obj.Generation, out var value) ? value : null;
        pose.Evaluate(view.Source, animator, core, state, placement, fraction, speechAmplitude: amplitude);
        var nodes = pose.Pose.Matrices;
        var origin = placement.Translation;
        if (visible) { sink.AddSkinnedModel(obj.Index * 4, core.Model0, nodes, origin, SurfaceState(0, clock, core), alpha); }
        if (visible && !state.RenderFirstOnly)
        {
            if (core.Model1 != 0)
            {
                sink.AddSkinnedModel((obj.Index * 4) + 1, core.Model1, nodes, origin, SurfaceState(1, clock, core), alpha);
            }

            if (core.Model2 != 0)
            {
                sink.AddSkinnedModel((obj.Index * 4) + 2, core.Model2, nodes, origin, SurfaceState(2, clock, core), alpha);
            }
        }

        if (visible) { RenderShadow(true); }

        // The items by the character's own time with the frame's fraction (101327A0: (cd+40 + frac)·0.05).
        var time = (clock + fraction) * TickTime.Seconds;
        var lightOrigin = origin + Vector3.UnitZ * ((core.Flags & CharacterFlags.Crouching) != 0 ? state.CrouchHeight : state.Height);
        Hold(world, sink, pose, view.Weapon, Weapon(state), time, alpha, lightOrigin, visible);
        Hold(world, sink, pose, view.Shield, Shield(state), time, alpha, lightOrigin, visible);
        if (visible) { LoadedArrows(world, sink, pose, state, time, alpha, lightOrigin); }
        if (highlighted) { sink.SetOccludedHighlight(Vector4.Zero); }

        void RenderShadow(bool skinned)
        {
            if ((state.Options & CharacterOptions.NoShadow) != 0) { return; }
            // The box's offset from the body's own matrix: after a prediction the body stands at the
            // head (ClientPrediction.End relinks only the arranged copies), while obj.WorldMatrix is the
            // server's copy — their difference put a walking guest's silhouette ahead by the lead.
            var center = world.Physics.Bounds(obj.Index).Center - world.Physics.WorldMatrix(obj.Index).Translation + placement.Translation;
            var cutscene = world[world.PlayerObject] is { } player && (player.Core.Flags & CharacterFlags.CutsceneCamera) != 0;
            sink.AddCharacterShadow(new CharacterShadow(obj.Index * 4, core.Model0,
                state.RenderFirstOnly ? 0 : core.Model1, state.RenderFirstOnly ? 0 : core.Model2,
                placement, center, skinned, state.PlayerNumber >= 0, cutscene, alpha));
        }
    }

    /// <summary>
    /// Ремейк: зелёный полупрозрачный силуэт союзника там, где его заслоняет мир. Приглушённый
    /// шалфейный тон и треть непрозрачности — силуэт читается, но не режет глаз в тёмных уровнях.
    /// </summary>
    public static readonly Vector4 AllyHighlight = new(0.45f, 0.78f, 0.55f, 0.35f);

    /// <summary>
    /// Ремейк: подсвечиваемый союзник того, за кого играет клиент, — персонаж другого игрока
    /// (<see cref="CharacterState.PlayerNumber"/>) с той же ненулевой стороной
    /// (<see cref="CharacterState.AllySide"/>: команда Света или Тьмы в кооперативе, команда TeamDM).
    /// NPC и спутники не подсвечиваются, поэтому в одиночной игре подсветки нет. Сам игрок, мёртвые
    /// и скрытые (noclip, 0x2000000) союзниками не считаются.
    /// </summary>
    public static bool IsAlly(ClientObject obj, ClientWorld world)
    {
        if (obj.Index == world.PlayerObject || obj.Class is not CharacterClient
            || world[world.PlayerObject] is not { Class: CharacterClient } player
            || (obj.Core.Flags & (CharacterFlags.Dead | Unseen)) != 0 || obj.Core.Model0 == 0)
        {
            return false;
        }

        ref readonly var state = ref StateOf(obj);
        return state.PlayerNumber >= 0 && state.AllySide != 0 && state.AllySide == StateOf(player).AllySide && state.Opacity != 0;
    }

    /// <summary>Союзник рисуется и вне портального графа вида: иначе за стеной соседнего помещения его не подсветить.</summary>
    public override bool SeenThroughWalls(ClientObject obj, ClientWorld world) => IsAlly(obj, world) && !InCutscene(world);

    private static bool InCutscene(ClientWorld world) =>
        world[world.PlayerObject] is { } player && (player.Core.Flags & CharacterFlags.CutsceneCamera) != 0;

    /// <summary>
    /// The state 1015BB40 draws a character's model slot with, as its surfaces see it: MODEL1 and
    /// MODEL2 run by the character's own tick · 0.05 without the frame's fraction (cd+40); MODEL0 by
    /// the float cd+1820 instead (<see cref="CharacterStep.SurfaceTimeOf"/>, the core's word 0), which
    /// only the Durzu's AI writes (GC:10081510, its lava cooling with its health) and which is 0 for
    /// every other character, so their MODEL0 surfaces hold their first frame
    /// (analysis/formats/surfaces.md §Время поверхностей). anim0, anim1 and time1 are 0.
    /// </summary>
    public static ModelAnimation SurfaceState(int slot, int clock, in ObjectCore core) =>
        new() { Time0 = slot == 0 ? CharacterStep.SurfaceTimeOf(core) : clock * TickTime.Seconds };

    /// <summary>
    /// How opaque a dead body is at its own <paramref name="clock"/> (1015BB40): v = 1 − ticks left ·
    /// 0.0025; above 0.6 the alpha is 1 − ((v − 0.6)·2.5)⁴, so it fades over the last 160 ticks to 0.
    /// A body that stays, or one past its tick, is whole.
    /// </summary>
    public static float CorpseAlpha(int corpseTick, int clock)
    {
        var left = corpseTick - clock;
        if (corpseTick <= 0 || left < 0)
        {
            return 1;
        }

        var v = 1 - (left * 0.0025f);
        if (v <= 0.6f)
        {
            return 1;
        }

        var f = (v - 0.6f) * 2.5f;
        return 1 - (f * f * f * f);
    }

    /// <summary>
    /// Messages 32 and 36 (10154B20): the eye of the character the client plays — the prediction's
    /// head at its look and place, or the server's copy between the ticks — with its camera's
    /// springs and traces; the field of view by the zoom and the far plane.
    /// </summary>
    public override bool OnCamera(ClientObject obj, ClientWorld world, out ClientCamera camera)
    {
        var (core, state, placement, _, eye, fraction) = Seen(obj, world, View(obj, world));
        if (!world.Prediction.HasHead || world.Prediction.Index != obj.Index)
        { state.Clock = world.RefreshTick + CharacterStep.ClockOffsetOf(core); }
        foreach (var candidate in world.Objects)
        {
            if (candidate.Class is AttachClient attach
                && attach.TryRiderCamera(candidate, world, obj.Index, out var siegeCamera))
            {
                camera = new ClientCamera(siegeCamera, eye.FieldOfView(state, fraction), state.FarPlane);
                return true;
            }
        }

        if (state.CutsceneTarget != obj.Index && world[state.CutsceneTarget] is { WaitsForParent: false } target
            && target.Generation == state.CutsceneGeneration && CutscenePresentation.TryCamera(target, world, out var cutscene))
        { camera = new ClientCamera(CharacterCamera.Shake(cutscene, state, fraction), eye.FieldOfView(state, fraction), state.FarPlane); return true; }
        var matrix = placement;
        if (obj.Index == world.PlayerObject)
        { matrix = eye.View(world.Physics, obj.Index, core, placement, fraction, CameraSettings(world), state); }
        else
        { matrix.Translation += (core.Flags & CharacterFlags.Crouching) != 0 ? state.CameraCrouchHead : state.CameraStandHead; }
        camera = new ClientCamera(matrix, eye.FieldOfView(state, fraction), state.FarPlane);
        return true;
    }

    /// <summary>The copy goes: the instances of the models in its hands with it.</summary>
    public override void OnDestroy(ClientObject obj, ClientWorld world)
    {
        if (obj.ClassData is CharacterView view)
        {
            view.Weapon.Dispose();
            view.Shield.Dispose();
        }
    }

    /// <summary>A character under AI or a script is not predicted (+308 &amp; 0x10000).</summary>
    // Not an AI's character, nor one waiting to appear: the server takes no step of it meanwhile.
    public override bool Predicts(ClientObject obj, ClientWorld world) => (obj.Core.Flags & (CharacterFlags.AiControlled | CharacterFlags.WaitSpawn | CharacterFlags.CutsceneCamera)) == 0;

    public override int PredictionImpactTick(ClientObject obj) => StateOf(obj).ServerImpactTick;

    /// <summary>На 148 мирах промахи непосредственно после воздействия занимали возраста 0–3; поздний бой считается отдельно.</summary>
    public const int ServerImpactWindowTicks = 3;

    public static bool IsServerImpactMiss(in PredictionCheck check) => check.Distance > ClientPrediction.MissTolerance
        && check.ImpactAge is >= 0 and <= ServerImpactWindowTicks;

    public override ulong PredictionPlacementRevision(ClientObject obj) => ((ulong)StateOf(obj).PlacementRevision << 32)
        | (uint)(obj.Core.Flags & (CharacterFlags.Noclip | CharacterFlags.WaitSpawn | CharacterFlags.Dead | CharacterFlags.Ghost | CharacterFlags.Spectator));

    public override bool TryCameraTarget(ClientObject obj, ClientWorld world, out Matrix4x4 matrix) => CutscenePresentation.TryCamera(obj, world, out matrix);

    /// <summary>
    /// A copy hung on a node asks for that node of the pose at the frame (<see cref="NodeAttachment.NodeMatrixMessage"/>;
    /// the original's message 33 with the skeleton, 100D8850 and 100E20A0): the pose as the frame draws it.
    /// </summary>
    public override int OnMessage(ClientObject obj, ClientWorld world, in ObjectMessage message)
    {
        // 0x1041 from a trail model in hand (10154B20): 1 while a melee attack runs.
        if (message.Code == GameMessages.ClientTrail)
        {
            var held = StateOf(obj);
            return ((held.WeaponFlags | held.ShieldFlags) & CharacterItemFlags.EvolveClientTrail) != 0 ? 1 : 0;
        }

        if (message.Code != NodeAttachment.NodeMatrixMessage || message.Data is not System.Runtime.CompilerServices.StrongBox<Matrix4x4> answer)
        {
            return base.OnMessage(obj, world, message);
        }

        var view = View(obj, world);
        if (view.Pose is not { } pose || (uint)message.Param0 >= (uint)pose.Pose.Matrices.Length)
        {
            return 0;
        }

        var (core, state, placement, animator, camera, fraction) = Seen(obj, world, view);
        placement.Translation += new Vector3(0, 0, camera.StepOffset(fraction));
        pose.Evaluate(view.Source, animator, core, state, placement, fraction);
        answer.Value = pose.Pose.Matrices[message.Param0];
        return 1;
    }

    public override IPredictionData CreatePredictionData(ClientObject obj, ClientWorld world) => new CharacterPrediction();

    /// <summary>
    /// A predicted frame (1015A720), in the order of the server's refresh so both come out the same:
    /// once a whole frame the camera, the counters, the box by the buttons, the animation with the
    /// server's part on the copy — the body's turn, the end of a full-body animation —; then the
    /// records' steps, the tail's up to its end only.
    /// </summary>
    public override void PredictFrame(ClientObject obj, ClientWorld world, ControlFrame frame, int end)
    {
        var prediction = world.Prediction;
        var side = Side(world);
        var data = (CharacterPrediction)prediction.Data!;
        ref var state = ref PredictedStateOf(world);
        var index = obj.Index;
        if (prediction.WholeFrame)
        {
            // The own tick, by the server's rule from where its last refresh left it (10133EE0).
            state.Clock++;
            var ahead = state.Clock - prediction.FrameTick;
            if (ahead > 0 || ahead < -64)
            {
                state.Clock = prediction.FrameTick;
            }

            data.Camera.Tick(world.Physics, index, prediction.Core, state, world.Physics.WorldMatrix(index), CameraSettings(world));
            CharacterStep.Counters(side, index, ref state, ref data.Motion);
            if ((prediction.Core.Flags & (CharacterFlags.Dead | CharacterFlags.Noclip)) == 0)
            {
                var crouch = (state.Buttons & ControlButtons.Crouch) != 0;
                CharacterStep.SetPhysics(side, index, ref state, ref data.Motion, crouch ? CharacterPhysicsType.Crouching : CharacterPhysicsType.Standing);
            }

            var view = View(obj, world);
            var input = new AnimationInput(state.Clock, prediction.Core.Velocity, data.Motion.Look, Player: true);
            var fullBody = (int)prediction.Core.Anim2;
            var fullBodyStart = prediction.Core.AnimationTick;
            data.Animator.Tick(view.Source, ref prediction.Core, ref state, input, server: true);
            prediction.Core.Anim1 = CharacterAnimator.WordOf(data.Animator.BodyYaw);
            // A tick of its own sounds once, the first time a frame reaches it (cd+20 & 8).
            var output = state.Clock > view.SoundClock ? world.Sound : null;
            data.Sounds.TickWater(output, world.Physics, prediction.Core, state, world.Physics.WorldMatrix(index).Translation);
            view.SoundClock = Math.Max(view.SoundClock, state.Clock);
            data.Sounds.Tick(output, world.Resources, view.Source, view.Dialogue(world, state.Dialogue), prediction.Core, state, data.Animator.Walk, state.Clock, world.Physics.WorldMatrix(index).Translation, fullBody, fullBodyStart);
        }

        CharacterStep.Refresh(side, index, ref state, ref data.Motion, frame, stands: false, end);
        if (data.Motion.Climbed > 0)
        {
            data.Camera.Climb(data.Motion.Climbed);
            data.Motion.Climbed = 0;
        }
    }

    public override Vector3 OnPhysicsAcceleration(ClientObject obj, ClientWorld world, float step) =>
        world.Prediction.Predicts(obj.Index) && world.Prediction.Data is CharacterPrediction data
            ? CharacterStep.Acceleration(Side(world), obj.Index, ref PredictedStateOf(world), ref data.Motion)
            : Vector3.Zero;

    public override int OnPhysicsEvent(ClientObject obj, ClientWorld world, PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info) =>
        code == PhysicsEvent.Collided && world.Prediction.Predicts(obj.Index)
            ? CharacterStep.Collided(Side(world), obj.Index, ref PredictedStateOf(world), info)
            : 0;

    // What the frame shows of the character: the prediction's head for the one the client plays,
    // else the server's copy between the ticks.
    private static (ObjectCore Core, CharacterState State, Matrix4x4 Placement, CharacterAnimator Animator, CharacterCamera Camera, float Fraction) Seen(ClientObject obj, ClientWorld world, CharacterView view)
    {
        var prediction = world.Prediction;
        if (prediction.HasHead && prediction.Index == obj.Index && prediction.Data is CharacterPrediction data)
        {
            var placement = EngineAngles.Matrix(data.Motion.Look);
            placement.Translation = prediction.WorldMatrix.Translation + prediction.VisualOffset;
            return (prediction.Core, PredictedStateOf(world), placement, data.Animator, data.Camera, prediction.Fraction);
        }

        return (obj.Core, StateOf(obj), world.InterpolatedMatrix(obj), view.Animator, view.Camera, world.Fraction);
    }

    // The own model fades as the camera comes to it (1013D720: (|offset| − 10)/CAMERA_FADE_OFFSET);
    // the remake does not draw it while it would be nearly gone.
    private static bool TooClose(CharacterCamera camera, in CharacterState state) =>
        state.CameraFade > 0 && (EngineAngles.Length(camera.Offset) - 10) / state.CameraFade < 0.1f;

    private static ClientCharacterSide Side(ClientWorld world) => world.Service(static w => new ClientCharacterSide(w));

    // The tick of the items in hand (1013BF40 → 10131C80): their models' instances, the slots' states
    // from the full-body animation's events, and the instances' refresh with the item's matrix by the
    // pose at the tick — worked out only when one wants it.
    private static void RefreshHeldItems(ClientObject obj, ClientWorld world, CharacterView view, int clock)
    {
        var state = StateOf(obj);
        var core = obj.Core;
        RefreshHeldItem(obj, world, view, view.Weapon, Weapon(state), core, state, clock);
        RefreshHeldItem(obj, world, view, view.Shield, Shield(state), core, state, clock);
    }

    private static void RefreshHeldItem(ClientObject obj, ClientWorld world, CharacterView view, HeldItemModels held, HeldItem item, ObjectCore core, CharacterState state, int clock)
    {
        held.SetModels(world, item.Model, item.Attach0, item.Attach1, item.Attach2);
        held.Events(view.Source, core.Anim2, core.AnimationTick, state, clock);
        if (!held.HasInstances || view.Pose is not { } pose)
        {
            return;
        }

        held.Refresh(obj, world, clock, new HeldItemPose(obj, world, view, pose, item, core, state), static at =>
        {
            at.Pose.Evaluate(at.View.Source, at.View.Animator, at.Core, at.State, at.Obj.WorldMatrix, 1);
            var origin = at.Pose.Body.Translation + Vector3.UnitZ * ((at.Core.Flags & CharacterFlags.Crouching) != 0 ? at.State.CrouchHeight : at.State.Height);
            return ItemMatrix(at.World, at.Pose, at.Item, origin);
        });
    }

    // What the matrix of an item in hand is worked out of, for a static lambda (ReviewV4 #242).
    private readonly record struct HeldItemPose(ClientObject Obj, ClientWorld World, CharacterView View, CharacterPose Pose, HeldItem Item, ObjectCore Core, CharacterState State);

    // An item in hand (10132540): its grip, point 0 of its own skeleton, at the attach point.
    private static Matrix4x4? ItemMatrix(ClientWorld world, CharacterPose pose, in HeldItem item, Vector3 lightOrigin)
    {
        var model = world.Files?.GetXmd(world.Resources.NameOf(item.Model));
        var grip = model?.Skeleton is { AttachPoints.Count: > 0 } own ? own.AttachPoints[0] : Vector3.Zero;
        var matrix = pose.ItemMatrix(item.Node, item.Point, grip, item.TurnsY, item.TurnsZ);
        if (matrix is not { } placement || model is null) { return matrix; }
        for (var slot = 1; slot <= 3; slot++)
        {
            var name = world.Resources.NameOf(item.Attach(slot));
            if (name.Equals("CTM:FireTorch", StringComparison.OrdinalIgnoreCase) || name.StartsWith("CTM:FireTorch:", StringComparison.OrdinalIgnoreCase))
            { return TorchPlacement.Constrain(world.Physics, model, placement, lightOrigin); }
        }
        return matrix;
    }

    // The item (101327A0) and, in its matrix, its attach models (10132910) with the item model's skeleton.
    private static void Hold(ClientWorld world, IRenderSink sink, CharacterPose pose, HeldItemModels held, in HeldItem item, float time, float alpha, Vector3 lightOrigin, bool visible)
    {
        if (item.Model == 0 || (item.Flags & CharacterItemFlags.NoViewModel) != 0
            || ItemMatrix(world, pose, item, lightOrigin) is not { } matrix)
        {
            return;
        }

        if (visible) { sink.AddModel(item.Model, matrix, held.ItemState(item.Model, time, Byte(alpha)), alpha); }
        else { sink.AddModelLights(item.Model, matrix, held.ItemState(item.Model, time, Byte(alpha))); }
        var skeleton = Skeleton(world, item.Model);
        for (var slot = 1; slot <= 3; slot++)
        {
            if (item.Attach(slot) is var model and > 0)
            {
                var animation = held.AttachState(slot, model, time, item.TurnsY, item.TurnsZ, item.Light, skeleton) with { LightOrigin = lightOrigin };
                if (visible) { sink.AddModel(model, matrix, animation); }
                else { sink.AddModelLights(model, matrix, animation); }
            }
        }
    }

    private static void LoadedArrows(ClientWorld world, IRenderSink sink, CharacterPose pose, in CharacterState state, float time, float alpha, Vector3 lightOrigin)
    {
        if (state.LoadedArrowCount == 0 || state.LoadedArrowModel == 0 || state.WeaponModel == 0
            || (state.WeaponFlags & CharacterItemFlags.NoViewModel) != 0
            || Skeleton(world, state.WeaponModel) is not { AttachPoints.Count: > 0 } bow
            || ItemMatrix(world, pose, Weapon(state), lightOrigin) is not { } matrix)
        { return; }
        var arrow = Skeleton(world, state.LoadedArrowModel);
        var nock = arrow is { AttachPoints.Count: > 0 } ? arrow.AttachPoints[0] : Vector3.Zero;
        var animation = new ModelAnimation { Time0 = time, Colors0 = ((uint)Byte(alpha) << 24) | 0xFFFFFF };
        for (var i = 0; i < state.LoadedArrowCount; i++)
        {
            // Точка 0 лука — тетива, точка 0 стрелы — хвостовик; ось стрелы совпадает с X лука.
            var stringPoint = bow.AttachPoints[0] + Vector3.UnitY * ((i - (state.LoadedArrowCount - 1) * 0.5f) * 0.35f);
            var placement = Formats.Models.Skinning.AttachMatrix(matrix, stringPoint, nock, 0, 0);
            sink.AddModel(state.LoadedArrowModel, placement, animation, alpha);
        }
    }

    private static HeldItem Weapon(in CharacterState state) =>
        new(state.WeaponModel, state.WeaponNode, state.WeaponPoint, state.WeaponTurnsY, state.WeaponTurnsZ, state.WeaponAttachModel0, state.WeaponAttachModel1, state.WeaponAttachModel2, state.WeaponLight, state.WeaponFlags);

    private static HeldItem Shield(in CharacterState state) =>
        new(state.ShieldModel, state.ShieldNode, state.ShieldPoint, state.ShieldTurnsY, state.ShieldTurnsZ, state.ShieldAttachModel0, state.ShieldAttachModel1, state.ShieldAttachModel2, state.ShieldLight, state.ShieldFlags);

    private static Formats.Models.Skeleton? Skeleton(ClientWorld world, int model) =>
        model == 0 ? null : world.Files?.GetXmd(world.Resources.NameOf(model))?.Skeleton;

    // An opacity as the byte of a state's COLORS0.
    private static byte Byte(float alpha) => (byte)Math.Clamp((int)MathF.Round(alpha * 255), 0, 255);

    // The client's own animation of the copy, made when first needed and again when its model or list changes.
    private static CharacterView View(ClientObject obj, ClientWorld world)
    {
        ref var state = ref StateOf(obj);
        if (obj.ClassData is CharacterView view && view.Model == obj.Core.Model0 && view.List == state.AnimationList)
        {
            return view;
        }

        var list = state.AnimationList == 0 ? "" : ResourceNames.Rest(world.Resources.NameOf(state.AnimationList));
        var skeleton = obj.Core.Model0 == 0 ? null : world.Files?.GetXmd(world.Resources.NameOf(obj.Core.Model0))?.Skeleton;
        var old = obj.ClassData as CharacterView;
        view = new CharacterView(obj.Core.Model0, state.AnimationList, new CharacterAnimationSource(world.Files, world.Resources, list), skeleton is null ? null : new CharacterPose(skeleton, (uint)obj.Index | ((uint)obj.Generation << 16)))
        {
            // The ticks that sounded stay sounded with another model or list; the items stay in hand.
            SoundClock = old?.SoundClock ?? int.MinValue,
            Sounds = old?.Sounds ?? new CharacterSounds(),
            Weapon = old?.Weapon ?? new HeldItemModels(),
            Shield = old?.Shield ?? new HeldItemModels(),
        };
        if (old?.Pose is { } oldPose && view.Pose is { } newPose) { newPose.CopyBlinkFrom(oldPose); }
        obj.ClassData = view;
        return view;
    }

    // The weapon or the shield as the frame and the tick take it from the state.
    private readonly record struct HeldItem(int Model, int Node, int Point, float TurnsY, float TurnsZ, int Attach0, int Attach1, int Attach2, byte Light, byte Flags)
    {
        public int Attach(int slot) => slot switch
        {
            1 => Attach0,
            2 => Attach1,
            _ => Attach2,
        };
    }

    private sealed class CharacterView(int model, int list, CharacterAnimationSource source, CharacterPose? pose)
    {
        public int Model { get; } = model;

        public int List { get; } = list;

        public CharacterAnimationSource Source { get; } = source;

        public CharacterPose? Pose { get; } = pose;

        public CharacterAnimator Animator { get; } = new();

        /// <summary>The camera while the character is played but not predicted.</summary>
        public CharacterCamera Camera { get; } = new();

        /// <summary>The sounds of its animations' events, as the server's copy has them.</summary>
        public CharacterSounds Sounds { get; init; } = new();

        /// <summary>The weapon's models in hand (cd+1860).</summary>
        public HeldItemModels Weapon { get; init; } = new();

        /// <summary>The shield's models in hand (cd+1972).</summary>
        public HeldItemModels Shield { get; init; } = new();

        /// <summary>
        /// The newest of its own ticks whose events sounded: the prediction steps a frame again and
        /// again, from copies whose clocks lag by different offsets, and a tick sounds once.
        /// </summary>
        public int SoundClock { get; set; } = int.MinValue;

        // The dialogue of the DLG: resource, read when it changes.
        private int _dialogueResource = -1;
        private Dialogue? _dialogue;

        public Dialogue? Dialogue(ClientWorld world, int resource)
        {
            if (resource != _dialogueResource)
            {
                _dialogueResource = resource;
                _dialogue = resource == 0 ? null : world.Files?.GetDialogue(ResourceNames.Rest(world.Resources.NameOf(resource)));
            }

            return _dialogue;
        }
    }
}

/// <summary>
/// What the prediction of a character keeps besides its core and state: the step's motion, the
/// animation (the channels, the body's heading), the camera's springs and the event cursor of the
/// full-body animation.
/// </summary>
internal sealed class CharacterPrediction : IPredictionData
{
    public CharacterMotion Motion = CharacterMotion.Default;

    public CharacterAnimator Animator { get; } = new();

    public CharacterCamera Camera { get; } = new();

    public CharacterSounds Sounds { get; } = new();

    public void CopyFrom(IPredictionData other)
    {
        var from = (CharacterPrediction)other;
        Motion = from.Motion;
        Animator.CopyFrom(from.Animator);
        Camera.CopyFrom(from.Camera);
        Sounds.CopyFrom(from.Sounds);
    }
}

/// <summary>
/// The client as the shared character code sees it while it predicts (<see cref="ICharacterSide"/>):
/// the client's physics with the copy under its index, no side effects of the server's — no voice
/// lines, damage, cheats or game object.
/// </summary>
internal sealed class ClientCharacterSide(ClientWorld world) : ICharacterSide
{
    public PhysicsWorld Physics => world.Physics;

    public bool IsServer => false;

    public bool IsPredicting => true;

    public bool CheatsAllowed(int index) => false;

    public bool Exists(int index) => world[index] is { WaitsForParent: false };

    public ref ObjectCore Core(int index) => ref world.Prediction.Predicts(index) ? ref world.Prediction.Core : ref world[index]!.Core;

    public CollisionFlags IntersectNotify(int index) => CollisionFlags.None;

    public bool GameTakes(int character, in ControlRecord record) => false;

    public bool CharacterTakes(int character, in ControlRecord record) => false;

    public void Dialogue(int character, int line)
    {
    }

    public void Damage(int character, int damage, DamageType type, Vector3? point)
    {
    }

    public int Random(int count) => 0;

    public int Send(int target, in ObjectMessage message) => world[target] is { } obj ? obj.Class.OnMessage(obj, world, message) : 0;
}
