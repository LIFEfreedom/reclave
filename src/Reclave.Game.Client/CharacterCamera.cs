using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

/// <summary>
/// How the client looks at the character it plays (the client variable control_cameramode and the
/// option THIRDPERSON of User.cfg): mode 0 is the first person, 1 behind the head, 2 twice as far, 3
/// over the shoulder. The original kept the mode in the character's options, which the server set
/// from the client's variable; the remake keeps it on the client, whose alone it is.
/// </summary>
public sealed class CharacterCameraSettings
{
    /// <summary>control_cameramode: 1 by default.</summary>
    public int Mode { get; set; } = 1;

    /// <summary>THIRDPERSON: the offset is traced and pushed off walls; without it the eye stays on the head.</summary>
    public bool ThirdPerson { get; set; } = true;

    /// <summary>cyclecameramode a, b (the exe binds G to 0, 1): the next mode, back to a after b.</summary>
    public void Cycle(int first, int last) => Mode = Mode >= last || Mode < first ? first : Mode + 1;
}

/// <summary>
/// The camera of the character a client plays (analysis/gameplay/character.md §Камера). A tick
/// (10133810 → 1013D720, with the counters of a predicted frame): the eye above the feet on a spring
/// (k = 320) to the standing or crouching head, the offset of the mode in the camera's axes on its
/// own (k = 160), the share of it that is free — a cone of 16 traces around it, the least of five
/// ticks (1013CD20) — on a third, the landing dip (1013BF40) and the zoom. A frame (message 32,
/// 1013ED20: 1013D4E0 and 1013E220): the eye between two ticks, the offset traced from it and
/// shortened to 0.95, four probes pushing it off walls, a last trace; the field of view by the zoom
/// (message 36, 10154B20). A stair the predicted copy climbs lowers the dip and the body's step
/// spring by its height, and they spring back (10157520, 1013BF40, 1013B170): the eye and the model
/// rise smoothly instead of jumping 12.5. The dead are seen from behind; the original circled them.
/// Not yet: the walk's bob. Shake (0x1011) and fading of the own model are implemented.
/// </summary>
public sealed class CharacterCamera
{
    private const int EyeSpring = 320;
    private const int OffsetSpring = 160;
    private const float MaxOffset = 127;

    // The world and brushes, and what blocks a camera (1013CD20, 1013E220).
    private const CollisionFlags Walls = CollisionFlags.World | CollisionFlags.PhysModel;
    private const CollisionFlags Solids = Walls | CollisionFlags.PhysObject;
    private const MediumFlags CameraSolid = MediumFlags.Solid | MediumFlags.PhysSolid | MediumFlags.PlayerSolid | MediumFlags.Glass | MediumFlags.CameraSolid;

    private Vector3 _head;
    private Vector3 _headRate;
    private Vector3 _previousHead;
    private Vector3 _offset;
    private Vector3 _offsetRate;
    private Vector3 _previousOffset;
    private float _distance;
    private float _distanceRate;
    private float _previousDistance;
    private float _dip;
    private float _dipRate;
    private float _previousDip;
    private float _step;
    private float _stepRate;
    private float _previousStep;
    private float _zoom = 1;
    private float _previousZoom = 1;
    private float _probeLeast = 1;
    private float _probe = 1;
    private int _probeTicks;

    /// <summary>The eye above the feet after the last tick.</summary>
    public Vector3 Head => _head;

    /// <summary>The offset in the camera's axes (right, down, forward) after the last tick.</summary>
    public Vector3 Offset => _offset;

    /// <summary>The free share of the offset after the last tick.</summary>
    public float Distance => _distance;

    /// <summary>The mode a character gets (10151FC0): the dead always 1, a zoom over 1 always 0.</summary>
    public static int ModeOf(in ObjectCore core, in CharacterState state, int mode) =>
        (core.Flags & CharacterFlags.Dead) != 0 ? 1 : state.Zoom <= 1 ? mode & 7 : 0;

    public void CopyFrom(CharacterCamera other)
    {
        _head = other._head;
        _headRate = other._headRate;
        _previousHead = other._previousHead;
        _offset = other._offset;
        _offsetRate = other._offsetRate;
        _previousOffset = other._previousOffset;
        _distance = other._distance;
        _distanceRate = other._distanceRate;
        _previousDistance = other._previousDistance;
        _dip = other._dip;
        _dipRate = other._dipRate;
        _previousDip = other._previousDip;
        _step = other._step;
        _stepRate = other._stepRate;
        _previousStep = other._previousStep;
        _zoom = other._zoom;
        _previousZoom = other._previousZoom;
        _probeLeast = other._probeLeast;
        _probe = other._probe;
        _probeTicks = other._probeTicks;
    }

    /// <summary>
    /// A tick of the character at <paramref name="matrix"/> (its view as the object's axes and its
    /// origin): the zoom, the dip, the eye's target, the mode's offset and its free share, the springs.
    /// </summary>
    public void Tick(PhysicsWorld physics, int index, in ObjectCore core, in CharacterState state, in Matrix4x4 matrix, CharacterCameraSettings settings)
    {
        _previousZoom = _zoom;
        _zoom = state.Zoom;

        // The body's step offset springs back to 0 (cd+1016…1024, 1013BF40).
        _previousStep = _step;
        CharacterSprings.StepFixed(ref _step, ref _stepRate, 0, EyeSpring);

        _previousDip = _dip;
        if ((core.Flags & (CharacterFlags.NoGravity | CharacterFlags.Dead | CharacterFlags.Noclip)) == 0)
        {
            CharacterSprings.StepFixed(ref _dip, ref _dipRate, state.LandingDip, EyeSpring);
        }
        else
        {
            _dip = state.LandingDip;
        }

        var head = (core.Flags & CharacterFlags.Crouching) != 0 ? state.CameraCrouchHead : state.CameraStandHead;
        var special = (core.Flags & CharacterFlags.CutsceneCamera) != 0 && state.CutsceneTarget == 0;
        var mode = special ? 1 : ModeOf(core, state, settings.Mode);
        var offset = mode switch
        {
            1 => state.CameraBehindHead,
            2 => state.CameraBehindHead * 2,
            3 => state.CameraShoulder,
            _ => Vector3.Zero,
        };
        if (special)
        {
            // GC:1013D720: +20 по вертикальной оси камеры, половина смещения,
            // угол приходит с серверной копией, включая позднее подключение.
            offset.Y += 20;
            offset *= 0.5f;
            var angle = state.CutsceneAngle * (2 * Math.PI);
            var sin = (float)Math.Sin(angle);
            var cos = Math.Cos(angle);
            offset = new Vector3((float)(offset.X * cos + offset.Z * sin), offset.Y, (float)(offset.Z * cos - offset.X * sin));
        }

        var free = 0f;
        var central = 1f;
        if (mode != 0)
        {
            var axes = new Axes(matrix, matrix.Translation + _head + new Vector3(0, 0, _dip));
            Probe(physics, index, core, axes, offset, out free, out central);
        }

        if (mode == 0 || free < 1)
        {
            var share = MathF.Max(0, (free - 0.2f) * 1.25f);
            offset *= share;
            free = ((free - 1) * share) + 1;
            central = ((central - 1) * share) + 1;
        }

        _previousHead = _head;
        _previousOffset = _offset;
        CharacterSprings.Step(ref _head, ref _headRate, head, EyeSpring);
        CharacterSprings.Step(ref _offset, ref _offsetRate, offset, OffsetSpring);
        _previousDistance = _distance;
        CharacterSprings.StepHundredths(ref _distance, ref _distanceRate, free, OffsetSpring);
        _distance = MathF.Min(_distance, central);
    }

    /// <summary>
    /// A predicted step climbed a stair of <paramref name="height"/> (10157520 with the prediction's
    /// flag): the dip and the body's step spring start that much lower, both ends of the tick.
    /// </summary>
    public void Climb(float height)
    {
        _dip -= height;
        _previousDip -= height;
        _step -= height;
        _previousStep -= height;
    }

    /// <summary>How far below its place the body is drawn at <paramref name="fraction"/> of the tick (1013B170).</summary>
    public float StepOffset(float fraction) => ((_step - _previousStep) * fraction) + _previousStep;

    /// <summary>
    /// The camera at <paramref name="fraction"/> of the tick for a character seen at
    /// <paramref name="view"/> — its look as the object's axes and its origin: the eye, the dip, and
    /// in the third person the offset as the traces leave it.
    /// </summary>
    public Matrix4x4 View(PhysicsWorld physics, int index, in ObjectCore core, Matrix4x4 view, float fraction, CharacterCameraSettings settings, CharacterState? state = null)
    {
        view.Translation += (core.Flags & CharacterFlags.Spectator) != 0 ? new Vector3(0, 0, 8) : Vector3.Lerp(_previousHead, _head, fraction);
        if ((core.Flags & (CharacterFlags.NoGravity | CharacterFlags.Dead | CharacterFlags.Noclip)) == 0)
        {
            view.Translation += new Vector3(0, 0, ((_dip - _previousDip) * fraction) + _previousDip);
        }

        if ((core.Flags & CharacterFlags.Noclip) == 0 && state is { } shaking)
        {
            view = Shake(view, shaking, fraction);
        }

        if ((core.Flags & CharacterFlags.Noclip) == 0 && settings.ThirdPerson)
        {
            view = ThirdPerson(physics, index, view, fraction);
            if ((core.Flags & CharacterFlags.CutsceneCamera) != 0 && state is { CutsceneTarget: 0 } orbit)
            {
                // GC:10065F40 смешивает строки right/forward уже после трассировки смещения.
                var previous = orbit.CutsceneAngle - 0.005f;
                var turns = (orbit.CutsceneAngle - previous) * fraction + previous;
                var angle = turns * 6.2831855;
                var sin = -(float)Math.Sin(angle);
                var cos = (float)Math.Cos(angle);
                var axes = new Axes(view, view.Translation);
                view = Axes.ToMatrix(axes.Right * cos + axes.Forward * sin, axes.Down,
                    axes.Forward * cos - axes.Right * sin, view.Translation);
            }
        }

        return view;
    }

    /// <summary>GC:1013DE60: мировой шум, огибающая 20%/70%, затем восстановление осей (2,1).</summary>
    public static Matrix4x4 Shake(Matrix4x4 view, in CharacterState state, float fraction)
    {
        var elapsed = unchecked((uint)(state.Clock - state.ShakeStart));
        if (state.ShakeDuration == 0 || elapsed > state.ShakeDuration) { return view; }
        var duration = (float)(state.ShakeDuration * 0.05);
        var age = (float)((elapsed + (double)fraction) * 0.05);
        var time = (float)((unchecked((uint)state.Clock) + (double)fraction) * 0.05);
        var fade = Math.Min(Math.Clamp(age / (float)(duration * 0.2), 0, 1),
            Math.Clamp((duration - age) / (float)(duration * (double)0.7f), 0, 1));
        var speed = (float)(state.ShakeSpeed * 0.1);
        var delta = new Vector3(Noise(0, duration, time, speed), Noise(1, duration, time, speed), Noise(2, duration, time, speed));
        delta *= (float)(fade * (double)state.ShakeStrength * (double)0.01f);
        var y = new Vector3(view.M21, view.M22, view.M23) + delta * 0.2f;
        var z = EngineAngles.Normalize(new Vector3(view.M31, view.M32, view.M33) + delta * 0.6f);
        // X пересоздаётся из Y и Z; первоначальное возмущение X исчезает, как в оригинале.
        var x = EngineAngles.Normalize(Vector3.Cross(y, z));
        y = Vector3.Cross(z, x);
        view.M11 = x.X; view.M12 = x.Y; view.M13 = x.Z;
        view.M21 = y.X; view.M22 = y.Y; view.M23 = y.Z;
        view.M31 = z.X; view.M32 = z.Y; view.M33 = z.Z;
        view.Translation += delta * 80;
        return view;
    }

    private static float Noise(int axis, float duration, float time, float speed)
    {
        // cd+1120 обнулён при создании, других писателей нет: зерно всегда 0.
        var phase = (float)(MFloatRandom.GetRand(axis) * (double)duration);
        var rate = (float)(MFloatRandom.GetRand(axis + 3) * 4.0 + (double)0.8f);
        return NoiseTables.Effect((float)((phase + (double)time) * speed * rate)) - 0.5f;
    }

    /// <summary>
    /// The field of view in degrees (message 36, 10154B20): 2·atan((1/z − 1)·u + 1), z the zoom
    /// between the ticks, u how far it is on its way to the zoom asked for; 90° without one.
    /// </summary>
    public float FieldOfView(in CharacterState state, float fraction)
    {
        var zoom = ((_zoom - _previousZoom) * fraction) + _previousZoom;
        var along = state.Zoom <= 1 ? 0 : (zoom - 1) / (state.Zoom - 1);
        var half = Math.Atan2(((1.0 / zoom) - 1) * along + 1, 1);
        return (float)(half * 2 * (180 / Math.PI));
    }

    // 1013E220: the offset from the eye, as far as the traces let it, pushed off walls.
    private Matrix4x4 ThirdPerson(PhysicsWorld physics, int index, Matrix4x4 view, float fraction)
    {
        var axes = new Axes(view, view.Translation);
        var eye = axes.Eye;
        var offset = axes.ToWorld(Vector3.Lerp(_previousOffset, _offset, fraction));
        var distance = ((_distance - _previousDistance) * fraction) + _previousDistance;
        if (Trace(physics, index, eye, eye + (offset * distance), Walls, out var hit))
        {
            distance = MathF.Min(distance, hit.Time * distance);
        }

        offset *= distance * 0.94999999f;
        var reach = EngineAngles.Length(offset);
        var at = eye + offset;
        var push = Vector3.Zero;
        push += Push(physics, index, at, axes.Right + axes.Forward);
        push += Push(physics, index, at, axes.Forward - axes.Right);
        push += Push(physics, index, at, axes.Down + axes.Forward);
        push += Push(physics, index, at, axes.Forward - axes.Down);
        if (EngineAngles.Length(push) > 0)
        {
            offset += push;
        }

        if (Trace(physics, index, eye, eye + offset, Walls, out hit))
        {
            offset *= hit.Time;
        }

        view.Translation = eye + offset;
        if (reach > 0)
        {
            // The camera turns to look past the push (100204C0 keeps the forward axis, the down one a hint).
            var forward = EngineAngles.Normalize(axes.Forward - (push / reach));
            var down = EngineAngles.Normalize(axes.Down - (forward * Vector3.Dot(axes.Down, forward)));
            var right = Vector3.Cross(down, forward);
            view = Axes.ToMatrix(right, down, forward, view.Translation);
        }

        return view;
    }

    // A probe 8 along a direction from where the camera would be: a wall there pushes it back.
    private static Vector3 Push(PhysicsWorld physics, int index, Vector3 at, Vector3 direction)
    {
        if (!Trace(physics, index, at, at + (direction * 8), Solids, out var hit))
        {
            return Vector3.Zero;
        }

        var facing = -Vector3.Dot(direction, hit.Plane.Normal);
        var near = MathF.Max(0, ((hit.Time * 8) - 5) * 0.33333334f);
        return direction * ((5 - (near * 5)) * (hit.Time - 1) * facing);
    }

    // 1013CD20 once a tick: the offset and 15 rays of a cone around it, 4 rings of 4 turned a bit
    // each tick, each shorter towards the rim; the free share is the least of five ticks, no more
    // than the offset's own. Noclip sees everything free.
    private void Probe(PhysicsWorld physics, int index, in ObjectCore core, in Axes axes, Vector3 offset, out float free, out float central)
    {
        free = 1;
        central = 1;
        if ((core.Flags & CharacterFlags.Noclip) != 0)
        {
            return;
        }

        var length = EngineAngles.Length(offset);
        if (length > MaxOffset)
        {
            offset *= MaxOffset / length;
            length = MaxOffset;
        }

        if (length <= 0)
        {
            return;
        }

        var eye = axes.Eye;
        var direction = axes.ToWorld(offset) * (1 / length);
        var right = axes.Right;
        var across = Vector3.Cross(-direction, right);
        Span<Vector3> ends = stackalloc Vector3[16];
        ends[0] = eye + (direction * length);
        var min = Vector3.Min(eye, ends[0]);
        var max = Vector3.Max(eye, ends[0]);
        var count = 1;
        for (var ring = 1; ring <= 4; ring++)
        {
            var cone = ((ring * 0.25) + (_probeTicks * 0.050000001)) * Math.PI * 0.25;
            var cos = Math.Cos(cone);
            var sin = Math.Sin(cone);
            var shorter = (float)((cos * cos * cos * cos * 0.60000002) + 0.40000001);
            for (var turn = 0; turn < 4; turn++, count++)
            {
                if (count >= ends.Length)
                {
                    continue;
                }

                var around = ((turn * 0.25) + (_probeTicks * 0.050000001)) * 2 * Math.PI;
                var ray = (direction * (float)cos) + (right * (float)(Math.Cos(around) * sin)) + (across * (float)(Math.Sin(around) * sin));
                ends[count] = eye + (ray * (length * shorter));
                min = Vector3.Min(min, ends[count]);
                max = Vector3.Max(max, ends[count]);
            }
        }

        var selection = physics.PushEmptySelection();
        var least = 1f;
        try
        {
            physics.SelectBox(selection, new Box3(min, max), Walls);
            var info = CollisionInfo.Create();
            if (physics.IntersectSelectionLine(selection, eye, ends[0], CollisionFlags.None, Walls, CameraSolid, true, ref info) && info.IsHit)
            {
                central = MathF.Min(central, info.Time);
            }

            for (var i = 1; i < ends.Length; i++)
            {
                info = CollisionInfo.Create();
                if (physics.IntersectSelectionLine(selection, eye, ends[i], CollisionFlags.None, Walls, CameraSolid, true, ref info) && info.IsHit && info.Time < least)
                {
                    least = info.Time;
                }
            }
        }
        finally
        {
            physics.PopSelection();
        }

        var smallest = MathF.Min(_probeLeast, least);
        _probeLeast = smallest;
        _probeTicks++;
        if ((core.Flags & CharacterFlags.Dead) != 0)
        {
            free = smallest;
            return;
        }

        if (_probeTicks != 5)
        {
            free = _probe;
            return;
        }

        free = Math.Clamp(smallest, 0, central);
        _probeLeast = central;
        _probe = free;
        _probeTicks = 0;
    }

    // A segment from the eye against the walls, the character itself left out.
    private static bool Trace(PhysicsWorld physics, int index, Vector3 from, Vector3 to, CollisionFlags walls, out CollisionInfo hit)
    {
        hit = CollisionInfo.Create();
        return physics.IntersectLine(from, to, CollisionFlags.None, walls, CameraSolid, index, true, ref hit) && hit.IsHit;
    }

    // The camera's axes of a view (1013D720 turns the object's matrix by −0.25 and 0.25): right is
    // its −Y, down its −Z, forward its X.
    private readonly struct Axes(in Matrix4x4 view, Vector3 eye)
    {
        public Vector3 Right { get; } = -new Vector3(view.M21, view.M22, view.M23);

        public Vector3 Down { get; } = -new Vector3(view.M31, view.M32, view.M33);

        public Vector3 Forward { get; } = new(view.M11, view.M12, view.M13);

        public Vector3 Eye { get; } = eye;

        public Vector3 ToWorld(Vector3 v) => (Right * v.X) + (Down * v.Y) + (Forward * v.Z);

        public static Matrix4x4 ToMatrix(Vector3 right, Vector3 down, Vector3 forward, Vector3 at) => new(
            forward.X, forward.Y, forward.Z, 0,
            -right.X, -right.Y, -right.Z, 0,
            -down.X, -down.Y, -down.Z, 0,
            at.X, at.Y, at.Z, 1);
    }
}
