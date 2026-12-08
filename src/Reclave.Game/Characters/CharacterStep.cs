using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Characters;

/// <summary>
/// The step of a character both sides run (docs/architecture.md §Персонажи; the original's code of
/// GameClasses.dll that the server's tick and the client's prediction share —
/// analysis/gameplay/physics.md §Персонаж): a refresh's frame of control records with a physics step
/// before every record that changes the input and one for the rest of the tick (101369C0), the step
/// with its sleep (10157520), the answers to physics events 0 and 2 (10159940) — movement by
/// branches (10158140) and the medium (10157850) — the counters of a tick (10133AD0), the records
/// (10134AD0), the view (10134870) and the box of a physics type (101562C0). Errors of the original
/// are fixed where decided (Р15, docs/decisions.md «Выбрано пользователем»), each marked.
/// </summary>
public static class CharacterStep
{
    /// <summary>A character's step up, set before every step (10158140): PHYS_STEPSIZE never counts.</summary>
    public const float StepSize = 12.5f;

    /// <summary>n.z of the steepest ground a character stands and jumps on (46°).</summary>
    public const float WalkableSlope = 0.6946584f;

    /// <summary>Backpedalling is 30% slower — players on the ground only (ReviewV2 G3).</summary>
    internal const float BackpedalFactor = 0.7f;

    /// <summary>Ticks of the head in a liquid before drowning starts.</summary>
    public const int DrowningTicks = 1200;

    private const float Inverse128 = 1f / 128;

    // ---- The core's words a character keeps its modes in ----

    /// <summary>The control mode (+356 bits 8–11).</summary>
    public static ControlMode ControlModeOf(in ObjectCore core) => (ControlMode)((core.Data3 >> 8) & 0xF);

    public static void SetControlMode(ref ObjectCore core, ControlMode mode) => core.Data3 = (core.Data3 & ~0xF00) | (((int)mode & 0xF) << 8);

    /// <summary>The physics type (+356 bits 12–15).</summary>
    public static CharacterPhysicsType PhysicsTypeOf(in ObjectCore core) => (CharacterPhysicsType)((core.Data3 >> 12) & 0xF);

    /// <summary>
    /// How far the character's own tick (cd+40) is behind the world's, −64…0 (+356 bits 0–7,
    /// 101524F0): a player's lags while its records do. Clients count its animations from it, the
    /// prediction its frames.
    /// </summary>
    public static int ClockOffsetOf(in ObjectCore core) => unchecked((sbyte)core.Data3);

    public static void SetClockOffset(ref ObjectCore core, int offset) => core.Data3 = (core.Data3 & ~0xFF) | (offset & 0xFF);

    /// <summary>
    /// The time MODEL0's surfaces run by (cd+1820, read by 1015BB40): only the Durzu's AI writes it
    /// (GC:10081510, its lava cooling with its health), 0 for every other character. The original
    /// sends it with the client data; the remake carries its bits in the core's word 0, which no
    /// character uses (its dialogue is in <see cref="CharacterState.Dialogue"/>), because
    /// <see cref="CharacterState"/> holds the codec's 128 fields (docs/decisions.md).
    /// </summary>
    public static float SurfaceTimeOf(in ObjectCore core) => BitConverter.Int32BitsToSingle(core.Data0);

    public static void SetSurfaceTime(ref ObjectCore core, float time) => core.Data0 = BitConverter.SingleToInt32Bits(time);

    /// <summary>The animation state (+332 bits 0–3): 0 ground, 2 falling, 3 swimming, 4 ladder, 5 flying, 6 dying or forced.</summary>
    public static int AnimationStateOf(in ObjectCore core) => core.Anim0 & 0xF;

    public static void SetAnimationState(ref ObjectCore core, int state) => core.Anim0 = (short)((core.Anim0 & ~0xF) | (state & 0xF));

    /// <summary>The base of the weapon's animation group (+332 bits 4–15); 4095 reads as 0.</summary>
    public static int WeaponBaseOf(in ObjectCore core)
    {
        var group = (ushort)core.Anim0 >> 4;
        return group == 4095 ? 0 : group;
    }

    /// <summary>
    /// A player normalises its move to run or walk (101521A0): a PLAYER object whose input is not
    /// raw.
    /// </summary>
    public static bool NormalisesInput(in ObjectCore core, in CharacterState state) =>
        (state.Options & CharacterOptions.RawInput) == 0 && (core.Collision & CollisionFlags.Player) != 0;

    // ---- A refresh ----

    /// <summary>
    /// A refresh's control and physics (slot 64, 101369C0). The objects around the swept box go into
    /// the character's selection and the character leaves the hash while it steps (unless it sleeps);
    /// the control angles come from the object's matrix. A player's refresh with no records this tick
    /// (<paramref name="stands"/>, CPlayer+288 = 0) has no physics and no turn at all. Without a frame
    /// (an NPC before stage 5's AI, a bot) the input is zero and one step takes the tick. Otherwise
    /// every record that changes the input is preceded by a step up to its place, then read; the rest
    /// of the tick — up to <paramref name="end"/>/128 for the prediction's tail — is one more step; an
    /// empty frame steps with the input it had. At the end the object turns to its control angles.
    /// False — a record could not be read.
    /// </summary>
    public static bool Refresh(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion, ControlFrame? frame, bool stands, int end = 128)
    {
        var physics = side.Physics;
        ref var core = ref side.Core(index);
        motion.RefreshStart = physics.WorldMatrix(index).Translation;
        if (motion.Sleep <= 4)
        {
            var bounds = physics.Bounds(index);
            var v = core.Velocity;
            var swept = new Box3(bounds.Min + v - new Vector3(16), bounds.Max + v + new Vector3(16));
            motion.Selection = physics.PushEmptySelection();
            physics.SelectBox(motion.Selection, Box3.Union(bounds, swept), side.IntersectNotify(index) | core.Collision | core.Intersection);
            physics.DisableHash(index);
        }

        motion.Angles = EngineAngles.FromMatrix(physics.WorldMatrix(index));
        var angles = motion.Angles;
        ComposeLook(side, index, ref state, ref motion, 0);
        if (stands)
        {
            Leave(physics, index, ref motion);
            return true;
        }

        var read = true;
        if (frame is null)
        {
            state.Move = Vector3.Zero;
            state.Buttons = ControlButtons.None;
            Step(side, index, ref state, ref motion, 1);
        }
        else
        {
            state.Rearm = (~state.Buttons | ControlButtons.Jump) & state.Rearm;
            motion.Accumulated = 0;
            var last = 0;
            for (var i = 0; i < frame.Count && read; i++)
            {
                var record = frame[i];
                if (ChangesInput(record, state, motion) && record.Time - last > 0)
                {
                    Step(side, index, ref state, ref motion, (record.Time - last) * Inverse128);
                    last = record.Time;
                }

                motion.Accumulated += record.Time * Inverse128;
                read = ApplyRecord(side, index, ref state, ref motion, record);
                state.Rearm &= ~state.Buttons | ControlButtons.Jump;
            }

            if (read)
            {
                if (end - last > 0)
                {
                    Step(side, index, ref state, ref motion, (end - last) * Inverse128);
                }

                motion.Accumulated += end * Inverse128;
            }
        }

        if (read)
        {
            if (state.SniperMode && state.SniperZoomReady && (core.Flags & CharacterFlags.Dead) == 0
                && (state.Buttons & ControlButtons.Attack2) != 0 && (state.ZoomButtons & ControlButtons.Attack2) == 0)
            { CycleSniperZoom(ref state); }
            state.ZoomButtons = state.Buttons;
            ComposeLook(side, index, ref state, ref motion, 1);
            core = ref side.Core(index);
            if ((core.Flags & CharacterFlags.Hidden) == 0 && Vector3.DistanceSquared(motion.Angles, angles) > 1e-10f)
            {
                physics.Turn(index, EngineAngles.Matrix(motion.Angles));
            }
        }

        Leave(physics, index, ref motion);
        return read;
    }

    /// <summary>
    /// One physics step of a character (10157520): a sleeping NPC skips it, unless its support has
    /// gone — the original left it floating (Р15, physics.md п. 6). A move of more than 128 since the
    /// refresh began is a teleport inside the step: the control angles come again from the matrix.
    /// The camera assist pulls the pitch into its dead zone between −0.055 and −0.045 — the original
    /// pulled it to −0.045 and made it jitter there (Р15, п. 12). An NPC on the ground still for a
    /// step counts towards sleep.
    /// </summary>
    public static void Step(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion, float dt)
    {
        var physics = side.Physics;
        ref var core = ref side.Core(index);
        if ((core.Flags & ObjectFlags.Destroyed) != 0)
        {
            return;
        }

        if (motion.Sleep > 4 && core.Velocity.LengthSquared() < 1e-4f && state.Move.LengthSquared() < 1e-4f && state.Buttons == ControlButtons.None)
        {
            if (Supported(side, index))
            {
                return;
            }

            motion.Sleep = 0;
        }

        var parameters = new MoveParameters { NoSideEffects = side.IsPredicting };
        physics.Move(motion.Selection, index, dt, ref parameters);
        core = ref side.Core(index);
        var world = physics.WorldMatrix(index);
        var moved = EngineAngles.Length(world.Translation - motion.RefreshStart);
        if (moved > 128 && state.Clock > 1)
        {
            motion.Angles = EngineAngles.FromMatrix(world);
        }

        if (motion.AssistPause == 0 && (state.Options & CharacterOptions.CameraAssist) != 0 && (core.Flags & CharacterFlags.Noclip) == 0)
        {
            var pull = MathF.Min(2, EngineAngles.Length(core.Velocity)) * 0.00125f * dt;
            if (motion.Angles.Y < -0.055f)
            {
                motion.Angles.Y += pull;
            }
            else if (motion.Angles.Y > -0.045f)
            {
                motion.Angles.Y -= pull;
            }

            ComposeLook(side, index, ref state, ref motion, dt + motion.Accumulated);
        }

        if (core.Velocity.LengthSquared() < 1e-4f && moved < 0.001f && state.PlayerNumber < 0 && (state.Air & 1) == 0)
        {
            motion.Sleep = (byte)Math.Min(motion.Sleep + 1, byte.MaxValue);
        }
        else
        {
            motion.Sleep = 0;
        }

        if (side.IsPredicting && parameters.StepUp > 0)
        {
            // 10157520 lowers the eye's and the body's springs by it in every step; the prediction's
            // frame gives the sum to its camera.
            motion.Climbed += parameters.StepUp;
        }
    }

    /// <summary>
    /// Physics event 0: the acceleration of a step (10159940). The media at three points — the chest
    /// (the feet − 8 + PHYS_SWIM_HEIGHT, no higher than the top), the box's bottom and 15 above its
    /// top — then the movement's Δv and the medium's gravity: a = 2·Δv + g. The engine integrates
    /// x += v·dt + a·dt²/2, so 2·Δv brings the velocity to the target in a tick.
    /// </summary>
    public static Vector3 Acceleration(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion)
    {
        var physics = side.Physics;
        ref var core = ref side.Core(index);
        var bounds = physics.Bounds(index);
        var position = physics.WorldMatrix(index).Translation;
        Span<Vector3> points =
        [
            new(position.X, position.Y, MathF.Min(state.SwimHeight + bounds.Min.Z, bounds.Max.Z)),
            new(position.X, position.Y, bounds.Min.Z),
            new(position.X, position.Y, bounds.Max.Z + 15),
        ];
        Span<MediumDescription> mediums = stackalloc MediumDescription[3];
        physics.GetMediums(motion.Selection, points, mediums);
        state.FeetMedium = mediums[1].MediumFlags;
        state.HeadMedium = mediums[2].MediumFlags;
        var applies = (core.Flags & CharacterFlags.GhostOrNoclip) == 0;
        var dv = Movement(side, index, ref state, ref motion, ModifiedMove(state.Move, state), mediums, out var flags);
        state.Air = (state.Air & ~1u) | ((flags >> 1) & 1);
        if ((state.Air & 1) == 0)
        {
            state.Air &= 0xFFFF0001;
        }

        var g = Medium(side, index, applies, (flags & 1) != 0, mediums[0]);
        return (2 * dv) + g;
    }

    /// <summary>
    /// Physics event 2: the character hit something (10159940). The hit of a surface counts on the
    /// server (<see cref="Impact"/>); on the ground a hard landing dips the camera, walkable ground
    /// ends the air time, a ladder surface (USER0 = 1) takes a player onto it. Landing with the jump
    /// held and re-armed jumps again at once and answers 1: the engine then neither stops nor slides
    /// the character. The original gave that jump no voice line, as the jump from the ground has
    /// (Р15).
    /// </summary>
    public static int Collided(ICharacterSide side, int index, ref CharacterState state, in CollisionInfo info)
    {
        var physics = side.Physics;
        if (info.IsHit)
        {
            if (side.IsServer && !side.IsPredicting)
            {
                Impact(side, index, ref state, info);
            }

            ref var core = ref side.Core(index);
            if (ControlModeOf(core) == ControlMode.Normal)
            {
                var n = info.Plane.Normal;
                var v = core.Velocity;
                var approach = -(((v.Z * n.Z) + (v.Y * n.Y) + (v.X * n.X)) / EngineAngles.Length(n));
                if (approach > 7 && n.Z > WalkableSlope)
                {
                    state.LandingDip = -((EngineAngles.Clamp01((approach - 7) * 0.06666667f) * 12) + 6);
                }

                if (n.Z > WalkableSlope)
                {
                    state.Air &= 0xFFFF0001;
                }

                if (info.Surface?.BaseFrame is { User.Count: > 0 } frame && frame.User[0] == 1 && state.PlayerNumber >= 0)
                {
                    SetControlMode(ref core, ControlMode.Ladder);
                    state.LadderPlane = new Vector4(n, info.Plane.D);
                }
            }
        }

        ref var mover = ref side.Core(index);
        if ((mover.Flags & (CharacterFlags.Dead | CharacterFlags.Immobile)) == 0 && (state.Rearm & state.Buttons & ControlButtons.Jump) != 0
            && ControlModeOf(mover) == ControlMode.Normal && info.IsHit && info.Plane.Normal.Z > WalkableSlope)
        {
            state.Rearm &= ~ControlButtons.Jump;
            var vz = mover.Velocity.Z;
            physics.AddVelocity(index, new Vector3(0, 0, MathF.Max(state.SpeedJump - MathF.Min(0, vz), state.SpeedJump)));
            if (side.IsServer)
            {
                side.Dialogue(index, CharacterLines.Jump);
            }

            Replace(state.Clock, ref state, WeaponBaseOf(side.Core(index)) + CharacterAnimations.Jump);
            return 1;
        }

        return 0;
    }

    /// <summary>
    /// The counters of a tick (10133AD0): the air time grows while in the air (to 127), the camera
    /// assist's pause runs out, more than 12 ticks in the air is falling; ladder ticks grow to 200.
    /// Drowning counts ticks with the point above the head in a liquid — the original counted physics
    /// calls with the chest point in it, so a character up to its chest drowned and the count ran
    /// with the input's rate (Р15, physics.md п. 7); after 1 200 ticks the server hurts it by 1 with a
    /// growing chance. The landing dip's target comes back to the eye by 2 a tick unless noclip,
    /// dead or without gravity (1013BF40 — the original's own camera did it on the client only; the
    /// remake counts it on both sides, so the state the owner gets agrees).
    /// </summary>
    public static void Counters(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion)
    {
        ref var core = ref side.Core(index);
        if ((state.Air & 1) != 0)
        {
            if ((state.Air & 0xFFFE) < 254)
            {
                state.Air = (state.Air & ~0xFFFEu) | (((state.Air & 0xFFFE) + 2) & 0xFFFE);
            }
        }
        else
        {
            state.Air &= 0xFFFF0001;
        }

        if (motion.AssistPause > 0)
        {
            motion.AssistPause--;
        }

        if (state.AirTicks > 12)
        {
            var animation = AnimationStateOf(core);
            if (animation != 2 && animation != 6 && (core.Flags & CharacterFlags.NoGravity) == 0)
            {
                SetAnimationState(ref core, 2);
            }
        }

        switch (ControlModeOf(core))
        {
            case ControlMode.Ladder:
                if (state.LadderTicks < 200)
                {
                    state.LadderTicks++;
                }

                break;
            case ControlMode.Forced:
                state.LadderPlane.W -= 0.05f;
                if (state.LadderPlane.W <= 0)
                {
                    SetControlMode(ref core, ControlMode.Normal);
                    state.LadderPlane.W = 0;
                }

                break;
        }

        if ((state.HeadMedium & MediumFlags.Liquid) != 0)
        {
            state.Drowning = (ushort)Math.Min(state.Drowning + 1, ushort.MaxValue);
            if (state.Drowning > DrowningTicks && side.IsServer && state.Drowning - DrowningTicks > side.Random(800))
            {
                side.Damage(index, 1, DamageType.Suffocate, null);
            }
        }
        else
        {
            state.Drowning = 0;
        }

        if ((core.Flags & (CharacterFlags.NoGravity | CharacterFlags.Dead | CharacterFlags.Noclip)) == 0)
        {
            state.LandingDip = MathF.Min(state.LandingDip + 2, 0);
        }
    }

    /// <summary>
    /// One control record (Char_ProcessControl, 10134AD0): the game object sees it first; buttons
    /// with their re-arming — jump keeps its own, the others are re-armed while up; a turn of the
    /// control angles (the pitch within ±0.249, the yaw around the circle) that pauses the camera
    /// assist; the move vector and its direction for the walk; the commands noclip (a cheat) and
    /// kill. The look is divided by the zoom; the aim lock comes with combat. False —
    /// the character cannot read records now.
    /// </summary>
    public static bool ApplyRecord(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion, in ControlRecord record)
    {
        if (side.GameTakes(index, record) || side.CharacterTakes(index, record))
        {
            return true;
        }

        ref var core = ref side.Core(index);
        if ((core.Flags & ObjectFlags.Destroyed) != 0)
        {
            return false;
        }

        var alive = (core.Flags & CharacterFlags.Dead) == 0;
        switch (record.Type)
        {
            case ControlType.Command when record.Size >= 1:
                Command(side, index, ref state, ref motion, record[0]);
                break;
            case ControlType.Buttons when record.Size == 4:
                var buttons = (ControlButtons)record.UInt32(0);
                state.Buttons = buttons;
                state.Rearm = (~buttons | ControlButtons.Jump) & (state.Rearm | (~buttons & ~ControlButtons.Jump));
                UpdateItemStance(ref core, state);
                break;
            case ControlType.Look when record.Size == 6:
                // GC:10134AD0: приближение уменьшает поворот мыши вместе с полем зрения.
                var turn = record.Int16Vector * (1f / (65536 * MathF.Max(1, state.Zoom)));
                if (alive)
                {
                    motion.Angles.Y = Math.Clamp(turn.Y + motion.Angles.Y, -0.249f, 0.249f);
                    motion.Angles.Z = (turn.Z + motion.Angles.Z + 2) % 1f;
                }

                ComposeLook(side, index, ref state, ref motion, motion.Accumulated);
                if (MathF.Abs(turn.Y) > 0.001f || (motion.Look.Y < -0.045f && motion.Look.Y > -0.055f))
                {
                    motion.AssistPause = 10;
                }

                break;
            case ControlType.Move:
                if (record.Size == 6)
                {
                    state.Move = MoveOf(record, state);
                    state.MoveDirection = MoveDirection(side.Core(index).Velocity, state, motion);
                }
                else
                {
                    state.MoveDirection = 0;
                    state.Move = Vector3.Zero;
                }

                break;
        }

        return true;
    }

    /// <summary>
    /// The view from the control angles (10134870): the pitch within ±0.205 for a normalised player and
    /// ±0.249 otherwise (AI, noclip). Aim assist and a forced look target come with combat; a dead
    /// character looks nowhere.
    /// </summary>
    public static void ComposeLook(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion, float fraction)
    {
        _ = fraction;
        ref var core = ref side.Core(index);
        var limit = (core.Flags & CharacterFlags.Noclip) != 0 || !NormalisesInput(core, state) ? 0.249f : 0.205f;
        motion.Angles.Y = Math.Clamp(motion.Angles.Y, -limit, limit);
        motion.Look = new Vector3(motion.Look.X, Math.Clamp(motion.Angles.Y, -limit, limit), motion.Angles.Z);
        if ((core.Flags & CharacterFlags.Dead) != 0)
        {
            motion.Look = Vector3.Zero;
        }
    }

    /// <summary>
    /// Changes the physics type (Char_SetPhysics, 101562C0): a BOX of the type's size — standing (W, W,
    /// H), crouching and dead (W, W, Hc), a spectator's cube, noclip without one — on the feet, and
    /// the flags of a character: WORLDTELEPORT + CHARACTER, PHYSOBJECT unless a ghost, PLAYER for a
    /// player; OFFSET + PHYSMOVEMENT + SLIDEABLE and PUSHABLE unless nonpushable (noclip only
    /// PHYSMOVEMENT), PUSHER for a player whatever the type. The origin moves by the types' offsets (a
    /// dead body's is up by PHYS_DEAD_RADIUS), and the new state is checked where it goes (slot 36):
    /// where it does not fit the type stays, unless <paramref name="telefrag"/> crushes what is there
    /// and tries once more. A dead body collides with the world and brushes — the original only with
    /// the world, so bodies fell through lifts and doors (Р15, п. 11). The original also removed a dead
    /// body whose new box did not fit (a spawndead NPC at its first try of a place); the remake keeps
    /// it, since the dead box is tried again until it fits (Р15, п. 11).
    /// </summary>
    public static bool SetPhysics(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion, CharacterPhysicsType type, bool telefrag = false, bool force = false)
    {
        var physics = side.Physics;
        ref var core = ref side.Core(index);
        var current = PhysicsTypeOf(core);
        if (type == current && !force)
        {
            return true;
        }

        var ghost = (core.Flags & CharacterFlags.Ghost) != 0;
        var player = state.PlayerNumber >= 0;
        var collision = CollisionFlags.WorldTeleport | CollisionFlags.Character | (ghost ? CollisionFlags.None : CollisionFlags.PhysObject) | (player ? CollisionFlags.Player : CollisionFlags.None);
        var living = PhysicsFlags.Offset | PhysicsFlags.PhysMovement | PhysicsFlags.Slideable
            | ((state.Options & CharacterOptions.NonPushable) != 0 ? PhysicsFlags.None : PhysicsFlags.Pushable);
        var physicsState = PhysicsState.Default;
        physicsState.MediumMask |= MediumFlags.PlayerSolid;
        switch (type)
        {
            case CharacterPhysicsType.Standing:
                physicsState.SetPrimitive(PrimitiveType.Box, new Vector3(state.Width, state.Width, state.Height), new Vector3(0, 0, state.Height));
                physicsState.Flags = living;
                physicsState.Collision = collision;
                physicsState.Intersection = ghost ? CollisionFlags.None : CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject;
                break;
            case CharacterPhysicsType.Crouching:
                physicsState.SetPrimitive(PrimitiveType.Box, new Vector3(state.Width, state.Width, state.CrouchHeight), new Vector3(0, 0, state.CrouchHeight));
                physicsState.Flags = living;
                physicsState.Collision = collision;
                physicsState.Intersection = ghost ? CollisionFlags.None : CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject | CollisionFlags.Character;
                break;
            case CharacterPhysicsType.Dead:
                physicsState.SetPrimitive(PrimitiveType.Box, new Vector3(state.Width, state.Width, state.CrouchHeight), new Vector3(0, 0, state.CrouchHeight));
                physicsState.Flags = living;
                physicsState.Collision = collision & (CollisionFlags.WorldTeleport | CollisionFlags.Player);
                physicsState.Intersection = ghost ? CollisionFlags.None : CollisionFlags.World | CollisionFlags.PhysModel;
                break;
            case CharacterPhysicsType.Noclip:
                physicsState.Flags = PhysicsFlags.PhysMovement;
                physicsState.Collision = CollisionFlags.WorldTeleport;
                physicsState.Intersection = CollisionFlags.None;
                break;
            case CharacterPhysicsType.Noclip2:
                physicsState.SetPrimitive(PrimitiveType.Box, new Vector3(4), new Vector3(0, 0, 49.12f));
                physicsState.Flags = PhysicsFlags.Offset | PhysicsFlags.PhysMovement | PhysicsFlags.Slideable | PhysicsFlags.Pushable;
                physicsState.Collision = CollisionFlags.WorldTeleport | CollisionFlags.Character | CollisionFlags.PhysObject;
                physicsState.Intersection = CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject | CollisionFlags.Character;
                break;
            case CharacterPhysicsType.Spectator:
                physicsState.SetPrimitive(PrimitiveType.Box, new Vector3(state.SpectatorSize), Vector3.Zero);
                physicsState.Flags = PhysicsFlags.Offset | PhysicsFlags.PhysMovement | PhysicsFlags.Slideable | PhysicsFlags.Pushable;
                physicsState.Collision = CollisionFlags.WorldTeleport;
                physicsState.Intersection = CollisionFlags.World;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), $"(CWObject_Character::Char_SetPhysics) Invalid type {type}.");
        }

        if (player)
        {
            physicsState.Flags |= PhysicsFlags.Pusher;
        }

        var position = physics.WorldMatrix(index).Translation + TypeOffset(type, state) - TypeOffset(current, state);
        var placed = physics.SetPhysicsAt(index, physicsState, position);
        if (!placed && telefrag)
        {
            List<int> crushed;
            var selection = physics.PushEmptySelection();
            try
            {
                physics.SelectIntersecting(selection, Matrix4x4.CreateTranslation(position), physicsState);
                crushed = [.. physics.GetSelection(selection)];
            }
            finally
            {
                physics.PopSelection();
            }

            foreach (var other in crushed)
            {
                if (other != index)
                {
                    side.Send(other, new ObjectMessage(GameMessages.Telefrag, Sender: index));
                }
            }

            placed = physics.SetPhysicsAt(index, physicsState, position);
        }

        motion.Sleep = 0;
        if (!placed)
        {
            return false;
        }

        core = ref side.Core(index);
        core.Data3 = (core.Data3 & ~0xF000) | ((int)type << 12);
        core.Flags &= ~CharacterFlags.TypeBits;
        core.Flags |= type switch
        {
            CharacterPhysicsType.Crouching when (core.Flags & CharacterFlags.NoCrouch) == 0 => CharacterFlags.Crouching,
            CharacterPhysicsType.Dead => CharacterFlags.Dead,
            CharacterPhysicsType.Noclip or CharacterPhysicsType.Noclip2 => CharacterFlags.Noclip,
            CharacterPhysicsType.Spectator => CharacterFlags.Noclip | CharacterFlags.Spectator,
            _ => ObjectFlags.None,
        };
        return true;
    }

    /// <summary>Starts a replacing animation (10137BE0) at <paramref name="tick"/>, the character's own (cd+40): a jump, a turn on the spot.</summary>
    public static void Replace(int tick, ref CharacterState state, int animation)
    {
        state.ReplacementAnimation = (short)animation;
        state.ReplacementTick = tick;
    }

    // Movement (10158140): Δv towards the target of the branch the character is in, and flags — bit
    // 0 "supported" (no gravity down), bit 1 "not on the ground".
    private static Vector3 Movement(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion, Vector3 move, ReadOnlySpan<MediumDescription> mediums, out uint flags)
    {
        var physics = side.Physics;
        ref var core = ref side.Core(index);
        flags = 0;
        core.StepSize = StepSize;
        var dv = Vector3.Zero;
        if (state.SwimTicks > 0)
        {
            state.SwimTicks--;
        }

        var look = motion.Look;
        var m = (core.Flags & CharacterFlags.Immobile) != 0 ? Vector3.Zero : move;
        if (NormalisesInput(core, state) && (core.Flags & CharacterFlags.GhostOrNoclip) == 0)
        {
            var length = MathF.Sqrt((m.Y * m.Y) + (m.X * m.X));
            var scale = length < 0.1f ? 0f
                : (state.Options & CharacterOptions.Pain) != 0 || length < 0.98f || (core.Flags & CharacterFlags.Crouching) != 0
                    || ((state.WeaponFlags | state.ShieldFlags) & CharacterItemFlags.ForceWalk) != 0 ? 0.5f
                : 1f;
            var k = length <= 0.001f ? 0 : scale / length;
            m.X *= k;
            m.Y *= k;
        }

        var full = EngineAngles.Matrix(look);
        var yaw = EngineAngles.Matrix(new Vector3(0, 0, look.Z));
        var jump = (state.Buttons & ControlButtons.Jump) != 0;
        var rearmedJump = (state.Buttons & state.Rearm & ControlButtons.Jump) != 0;
        var world = physics.WorldMatrix(index);
        if ((core.Flags & CharacterFlags.FreeFlying) != 0)
        {
            var t = Along(full, m, state, withUp: true);
            if (jump)
            {
                t.Z = MathF.Min(t.Z + 8, 8);
            }

            var v = core.Velocity;
            dv = Vector3.Lerp(t * 2.5f, v, 0.9f) - v;
            SetAnimationState(ref core, 5);
            return Finish(side, index, ref state, ref motion, dv);
        }

        switch (ControlModeOf(core))
        {
            case ControlMode.Ladder:
                var n = new Vector3(state.LadderPlane.X, state.LadderPlane.Y, state.LadderPlane.Z);
                if (n.Z > 0.9f || (n.Z * world.M13) + (n.Y * world.M12) + (n.X * world.M11) > 0)
                {
                    SetControlMode(ref core, ControlMode.Normal);
                    break;
                }

                var wall = world;
                wall.Translation -= n * 0.05f;
                var touch = CollisionInfo.Create();
                if (!physics.IntersectState(motion.Selection, core.Physics, world, wall, index, ref touch))
                {
                    // The wall ended: over its top when the character climbed up (Р15, п. 8).
                    motion.OverLadderTop = m.X > 0;
                    SetControlMode(ref side.Core(index), ControlMode.Normal);
                    return Finish(side, index, ref state, ref motion, Vector3.Zero);
                }

                core = ref side.Core(index);
                flags |= 1;
                if ((core.Flags & CharacterFlags.Dead) == 0 && rearmedJump)
                {
                    state.Rearm &= ~ControlButtons.Jump;
                    flags |= 2;
                    state.LadderTicks = 0;
                    physics.SetVelocity(index, new Vector3(n.X * 6, n.Y * 6, 12));
                    if (side.IsServer)
                    {
                        side.Dialogue(index, CharacterLines.Jump);
                    }

                    Replace(state.Clock, ref state, CharacterAnimations.Jump);
                    SetControlMode(ref side.Core(index), ControlMode.Normal);
                    return Finish(side, index, ref state, ref motion, Vector3.Zero);
                }

                var climb = m.X * state.SpeedForward * 0.25f;
                var along = climb * n.Z;
                physics.SetVelocity(index, new Vector3(-(n.X * along), -(n.Y * along), climb - (along * n.Z)));
                core = ref side.Core(index);
                if (AnimationStateOf(core) != 4)
                {
                    SetAnimationState(ref core, 4);
                }

                return Finish(side, index, ref state, ref motion, Vector3.Zero);
            case ControlMode.Forced:
                m = new Vector3(state.LadderPlane.X, state.LadderPlane.Y, state.LadderPlane.Z);
                break;
        }

        if ((core.Flags & CharacterFlags.NoGravity) != 0)
        {
            flags |= 1;
        }

        if ((mediums[0].MediumFlags & MediumFlags.Liquid) != 0)
        {
            var t = Along(full, m, state, withUp: true);
            if (jump)
            {
                t.Z = MathF.Min(t.Z + 8, 8);
            }

            var bottom = world;
            bottom.M43 -= 8;
            var floor = CollisionInfo.Create();
            var standsOnBottom = physics.IntersectState(motion.Selection, core.Physics, world, bottom, index, ref floor) && floor.IsHit;
            core = ref side.Core(index);
            var v = core.Velocity;
            if ((state.HeadMedium & MediumFlags.Liquid) != 0 || !standsOnBottom)
            {
                if (EngineAngles.Length(v) <= 2 || look.Y >= -0.05f)
                {
                    t.Z = MathF.Min(t.Z + 2, 8);
                }

                SetAnimationState(ref core, 3);
                state.SwimTicks = 5;
            }

            t *= 0.9f;
            var reach = EngineAngles.Length(t);
            var d = t + mediums[0].Velocity - v;
            dv = EngineAngles.Normalize(d) * MathF.Min(EngineAngles.Length(d) * 0.25f, MathF.Max(0, reach * 0.11111111f));
            return Finish(side, index, ref state, ref motion, dv);
        }

        var walk = m;
        if (walk.X < 0 && NormalisesInput(core, state) && (core.Flags & CharacterFlags.GhostOrNoclip) == 0)
        {
            // Backpedalling is 30% slower: players on the ground only. AI, flight, liquid
            // and NoGravity keep full speed; the air steering below shares this target.
            walk.X *= BackpedalFactor;
        }

        var target = (core.Flags & CharacterFlags.Dead) == 0 ? Along(yaw, walk, state, withUp: false) : Vector3.Zero;
        var probe = world;
        probe.M43 -= 0.02f;
        var contact = CollisionInfo.Create();
        var blocked = physics.IntersectState(motion.Selection, core.Physics, world, probe, index, ref contact);
        core = ref side.Core(index);
        var hasContact = contact.IsHit;
        var grounded = hasContact && blocked;
        var onGround = grounded;
        if (!grounded)
        {
            flags |= 2;
            onGround = state.AirTicks < 3;
        }

        if (onGround && (core.Flags & CharacterFlags.NoGravity) == 0)
        {
            var normal = EngineAngles.Normalize(hasContact ? contact.Plane.Normal : Vector3.UnitZ);
            var slope = 1f;
            if (hasContact)
            {
                if (normal.Z > WalkableSlope)
                {
                    target.Z += -(((normal.X * target.X) + (normal.Z * target.Z) + (normal.Y * target.Y)) / (((normal.X + normal.Y) * 0) + normal.Z));
                }

                if (normal.Z < WalkableSlope)
                {
                    slope = normal.Z <= 0 ? 0 : MathF.Abs(0.5f - normal.Z) - MathF.Abs(0.5f - normal.Z - 1) + 1;
                }
            }

            var input = (MathF.Sqrt((m.Y * m.Y) + (m.X * m.X)) * 0.65f) + 0.35f;
            var control = EngineAngles.Clamp01(input) * slope;
            var carrier = Vector3.Zero;
            if (hasContact)
            {
                var other = contact.Object;
                if (other >= 0 && side.Exists(other) && (side.Core(other).Collision & CollisionFlags.Character) != 0)
                {
                    // Standing on someone's head slides off it at 8.
                    carrier = world.Translation - physics.WorldMatrix(other).Translation;
                    carrier.Z = 0;
                    carrier = EngineAngles.Normalize(carrier) * 8;
                }
                else
                {
                    carrier = contact.Velocity;
                }
            }

            core = ref side.Core(index);
            var v = core.Velocity;
            var reach = EngineAngles.Length(target);
            var d = new Vector3(target.X + carrier.X - v.X, target.Y + carrier.Y - v.Y, carrier.Z + target.Z - v.Z);
            var dl = EngineAngles.Length(d);
            if (dl > 0.001f)
            {
                dv = EngineAngles.Normalize(d) * MathF.Min(dl * 0.5f, MathF.Max(2.6f, reach * 0.5f));
            }

            dv *= control;
            if (!grounded)
            {
                dv.Z = 0;
            }

            if (AnimationStateOf(core) != 6)
            {
                SetAnimationState(ref core, 0);
            }

            if (hasContact && normal.Z > WalkableSlope)
            {
                if (grounded && carrier.LengthSquared() == 0)
                {
                    flags |= 1;
                }

                if ((core.Flags & (CharacterFlags.Dead | CharacterFlags.Immobile)) != 0 || !rearmedJump)
                {
                    if (dv.Z < 0)
                    {
                        dv.Z = 0;
                    }
                }
                else
                {
                    state.Rearm &= ~ControlButtons.Jump;
                    dv.Z = 0;
                    var vz = core.Velocity.Z;
                    physics.AddVelocity(index, new Vector3(0, 0, MathF.Max(state.SpeedJump - MathF.Min(0, vz), state.SpeedJump)));
                    core = ref side.Core(index);
                    flags |= 2;
                    dv.X = (core.Velocity.X * 0.2f) + (dv.X * 0.2f);
                    dv.Y = (core.Velocity.Y * 0.2f) + (dv.Y * 0.2f);
                    if (side.IsServer)
                    {
                        side.Dialogue(index, CharacterLines.Jump);
                    }

                    Replace(state.Clock, ref state, WeaponBaseOf(core) + CharacterAnimations.Jump);
                }
            }

            return Finish(side, index, ref state, ref motion, dv);
        }

        if ((core.Flags & CharacterFlags.NoGravity) != 0)
        {
            var t = Along(full, m, state, withUp: true) * 2.5f;
            var v = core.Velocity;
            dv = Vector3.Lerp(t, v, 0.9f) - v;
            return Finish(side, index, ref state, ref motion, dv);
        }

        // In the air: the input speeds up along its direction, up to its own speed.
        {
            var v = core.Velocity;
            target.Z = 0;
            var reach = EngineAngles.Length(target);
            var s = reach <= 0 ? 0 : ((v.X * target.X) + (v.Y * target.Y)) / reach;
            if (s < 0)
            {
                s = 0;
            }

            if (reach > s)
            {
                var k = (reach - s) / reach;
                var d = new Vector3(target.X * k, target.Y * k, 0);
                dv = EngineAngles.Normalize(d) * MathF.Min(EngineAngles.Length(d) * 0.16666667f, MathF.Max(0, reach * 0.06666667f));
            }

            return Finish(side, index, ref state, ref motion, dv);
        }
    }

    // The end of every branch (10158140 after LABEL_119): leaving a ladder over its top after five
    // ticks throws the character up at 18 — the original threw it on any exit but the jump, turning
    // away included (Р15, п. 8); the jump re-arms when released.
    private static Vector3 Finish(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion, Vector3 dv)
    {
        if (ControlModeOf(side.Core(index)) != ControlMode.Ladder)
        {
            if (state.LadderTicks > 5 && motion.OverLadderTop)
            {
                side.Physics.SetVelocity(index, new Vector3(0, 0, 18));
                if (side.IsServer)
                {
                    side.Dialogue(index, CharacterLines.Jump);
                }

                Replace(state.Clock, ref state, CharacterAnimations.Jump);
                SetControlMode(ref side.Core(index), ControlMode.Normal);
            }

            motion.OverLadderTop = false;
            state.LadderTicks = 0;
        }

        if ((state.Buttons & ControlButtons.Jump) == 0)
        {
            state.Rearm |= ControlButtons.Jump;
        }

        return dv;
    }

    // The medium at the chest (10157850): drag towards the medium's velocity by THICKNESS·|Δv| a
    // call (slot 49), and gravity −2·(1 − DENSITY), none when supported. Ghosts and noclip feel none.
    private static Vector3 Medium(ICharacterSide side, int index, bool applies, bool supported, MediumDescription medium)
    {
        if (!applies)
        {
            return Vector3.Zero;
        }

        var v = side.Core(index).Velocity;
        var drag = medium.Thickness * EngineAngles.Length(medium.Velocity - v);
        side.Physics.AccelerateTo(index, medium.Velocity, new Vector3(drag));
        var g = (1 - medium.Density) * -2f;
        return new Vector3(0, 0, supported && g < 0 ? 0 : g);
    }

    // The move vector through a script's modifiers (10133C40): no forward while NoForward is on, each
    // axis away from 0 by the offset (not across it), then times the scale.
    private static Vector3 ModifiedMove(Vector3 move, in CharacterState state)
    {
        static float Axis(float value, float offset, float scale)
        {
            if (value > 0)
            {
                value = MathF.Max(0, value + offset);
            }
            else if (value < 0)
            {
                value = MathF.Min(0, value - offset);
            }

            return value * scale;
        }

        var x = state.NoForward > 0 ? 0 : move.X;
        return new Vector3(Axis(x, state.MoveOffset, state.MoveScale), Axis(move.Y, state.MoveOffset, state.MoveScale), Axis(move.Z, state.MoveOffset, state.MoveScale));
    }

    // The target velocity of a branch: the rows of the view (or of the yaw alone) times the move
    // vector's axes and their speeds.
    private static Vector3 Along(in Matrix4x4 view, Vector3 m, in CharacterState state, bool withUp)
    {
        var t = (new Vector3(view.M11, view.M12, view.M13) * (m.X * state.SpeedForward))
            + (new Vector3(view.M21, view.M22, view.M23) * (m.Y * state.SpeedSide));
        return withUp ? t + (new Vector3(view.M31, view.M32, view.M33) * (m.Z * state.SpeedUp)) : t;
    }

    // The direction of the move for the walks (10134AD0, record 3): the input's turn in the view's
    // axes, or with nothing forward or back the velocity's turn against the view's yaw, each wrapped
    // to a half turn as the original does (the FPU rounds to nearest; the sum on its stack); a byte
    // of turns, the last cast truncating.
    private static byte MoveDirection(Vector3 velocity, in CharacterState state, in CharacterMotion motion)
    {
        float direction;
        if (state.Move.X == 0)
        {
            var turn = (float)((double)CharacterAnimator.WrapHalf(-EngineAngles.Turns(velocity.X, velocity.Y)) + 2 - CharacterAnimator.WrapHalf(motion.Look.Z));
            direction = CharacterAnimator.Fraction(turn);
        }
        else
        {
            direction = EngineAngles.Turns(state.Move.X, state.Move.Y);
        }

        return float.IsNaN(direction) ? (byte)0 : unchecked((byte)(long)(direction * 256));
    }

    // The hit of a surface (1014D880; the server's only): of the world or a brush, not of a
    // character. Strength s = v_n + 0.25·|v_t|·(1 + v_n/|v|)/2: over 12 a voice line (22, 23, 24 by
    // strength), over 24 damage (s − 24)·0.1·max health when it is more than 5. The camera's shake
    // comes with the camera.
    private static void Impact(ICharacterSide side, int index, ref CharacterState state, in CollisionInfo info)
    {
        var hit = info.Object;
        if (hit < 0 || !side.Exists(hit) || (side.Core(hit).Collision & CollisionFlags.PhysModel) == 0)
        {
            return;
        }

        var v = side.Core(index).Velocity;
        var speed = EngineAngles.Length(v);
        if (speed <= 0.0099999998f)
        {
            return;
        }

        var n = info.Plane.Normal;
        var dot = (v.Z * n.Z) + (v.Y * n.Y) + (v.X * n.X);
        var vn = MathF.Abs(dot);
        var strength = (EngineAngles.Length(v + (n * vn)) * ((MathF.Abs(dot / speed) + 1) * 0.5f) * 0.25f) + vn;
        if (strength <= 12)
        {
            return;
        }

        var line = strength <= 19 ? CharacterLines.LandLight : strength <= 27 ? CharacterLines.LandMedium : CharacterLines.LandHard;
        if (strength > 24)
        {
            var damage = (strength - 24) * 0.1f * state.MaxHealth;
            if (damage > 5)
            {
                var at = side.Physics.WorldMatrix(index).Translation;
                side.Damage(index, (int)damage, DamageType.None, (side.Core(index).Collision & CollisionFlags.Player) != 0 ? at + new Vector3(0, 0, 80) : null);
                if ((side.Core(index).Flags & CharacterFlags.Dead) != 0)
                {
                    return;
                }
            }
        }

        side.Dialogue(index, line);
    }

    // Ввод игрока ограничен по осям (docs/architecture.md §Сервер, «Ввод от клиентов»).
    // NPC с RawInput передаёт в тех же единицах коэффициент своей скорости.
    private static Vector3 MoveOf(in ControlRecord record, in CharacterState state)
    {
        var move = record.Int16Vector * (1f / 256);
        // Сырой кадр NPC хранит отношение скорости ИИ к базовой, в том числе > 1 (Р15).
        // Ограничение клиентского ввода игрока сохраняется даже при RawInput.
        return state.PlayerNumber < 0 && (state.Options & CharacterOptions.RawInput) != 0
            ? move : Vector3.Clamp(move, -Vector3.One, Vector3.One);
    }

    // noclip / noclip2 (101569F0) — a cheat that toggles the type, standing again when it is on; not
    // for a spectator. kill — 10 000 of damage to itself, not in noclip.
    private static void Command(ICharacterSide side, int index, ref CharacterState state, ref CharacterMotion motion, byte command)
    {
        ref var core = ref side.Core(index);
        switch (command)
        {
            case ControlCommands.Noclip or ControlCommands.Noclip2:
                if ((core.Flags & CharacterFlags.Spectator) != 0 || !side.CheatsAllowed(index))
                {
                    return;
                }

                var type = command == ControlCommands.Noclip ? CharacterPhysicsType.Noclip : CharacterPhysicsType.Noclip2;
                SetPhysics(side, index, ref state, ref motion, (core.Flags & CharacterFlags.Noclip) == 0 ? type : CharacterPhysicsType.Standing);
                break;
            case ControlCommands.Kill when side.IsServer && (core.Flags & (CharacterFlags.Noclip | CharacterFlags.Spectator)) == 0:
                side.Damage(index, 10000, DamageType.None, null);
                break;
        }
    }

    /// <summary>Общий шаг сервера и предсказания: цикл зума и запрет движения вперёд.</summary>
    public static void CycleSniperZoom(ref CharacterState state)
    {
        state.Zoom = state.Zoom < state.SniperZoom1 ? state.SniperZoom1 : state.Zoom < state.SniperZoom2 ? state.SniperZoom2 : 1;
        state.NoForward = state.Zoom > 1 ? 1 : 0;
    }

    /// <summary>Стойка блока выполняется сервером и предсказанием.</summary>
    public static void UpdateItemStance(ref ObjectCore core, in CharacterState state)
    {
        var blocking = (state.Buttons & ControlButtons.Attack2) != 0
            && (state.ShieldFlags & CharacterItemFlags.CanBlock) != 0;
        core.Flags = blocking ? core.Flags | CharacterFlags.Blocking : core.Flags & ~CharacterFlags.Blocking;
    }

    // Whether a still NPC stands on something: the box 0.02 lower meets it.
    private static bool Supported(ICharacterSide side, int index)
    {
        var world = side.Physics.WorldMatrix(index);
        var probe = world;
        probe.M43 -= 0.02f;
        var info = CollisionInfo.Create();
        return side.Physics.IntersectState(-1, side.Core(index).Physics, world, probe, index, ref info);
    }

    private static Vector3 TypeOffset(CharacterPhysicsType type, in CharacterState state) =>
        type == CharacterPhysicsType.Dead ? new Vector3(0, 0, state.DeadRadius) : Vector3.Zero;

    // The end of a refresh: back into the hash, the selection dropped.
    private static void Leave(PhysicsWorld physics, int index, ref CharacterMotion motion)
    {
        if (motion.Selection == -1)
        {
            return;
        }

        physics.EnableHash(index);
        physics.PopSelection();
        motion.Selection = -1;
    }

    // Whether a record changes the input (10156060): new buttons, a new move vector, or a turn of the
    // view while the character has been in the air for two ticks at most.
    private static bool ChangesInput(in ControlRecord record, in CharacterState state, in CharacterMotion motion)
    {
        switch (record.Type)
        {
            case ControlType.Buttons:
                return record.Size == 4 && record.UInt32(0) != (uint)state.Buttons;
            case ControlType.Look:
                if (record.Size != 6 || state.AirTicks > 2)
                {
                    return false;
                }

                var turn = record.Int16Vector * (1f / 65536);
                var look = new Vector3(motion.Look.X, Math.Clamp(turn.Y + motion.Look.Y, -0.249f, 0.249f), turn.Z + motion.Look.Z);
                return look != motion.Look;
            case ControlType.Move:
                var move = record.Size == 6 ? MoveOf(record, state) : Vector3.Zero;
                return move != state.Move;
            default:
                return false;
        }
    }
}

/// <summary>Numbers of a character's voice lines in its dialogue (Dialogues\Default.xrg).</summary>
public static class CharacterLines
{
    public const int Jump = 20;
    public const int LandLight = 22;
    public const int LandMedium = 23;
    public const int LandHard = 24;
    public const int Pain = 25;
    public const int PainHard = 26;
    public const int Death = 27;
}

/// <summary>Numbers of Anim_Default a character's step starts: within a weapon's group of 28.</summary>
public static class CharacterAnimations
{
    public const int Jump = 9;
}
