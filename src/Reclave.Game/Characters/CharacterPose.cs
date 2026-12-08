using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Animations;
using Reclave.Formats.Models;

namespace Reclave.Game.Characters;

/// <summary>
/// Скелет кадра (GC1013B170/1013AA30; analysis/gameplay/character.md §Скелет персонажа):
/// корпус интерполирует курс, у летуна также крен/тангаж в порядке Y → X → Z.
/// Смерть берёт курс объекта, лестница — нормаль стены. На корпус накладываются каналы,
/// взгляд позвоночника/головы, исходные крепления, веки по собственным часам и челюсть по PCM.
/// </summary>
public sealed class CharacterPose(Skeleton skeleton, uint blinkSeed = 1)
{
    // Pitch of a player's look the head follows (1013AA30): ±0.15 of a turn.
    private const float LookPitch = 0.15000001f;

    // The waist, the chest, the neck and the head (character.md: nodes 9 and 8, 10 and 11).
    private static readonly ImmutableArray<int> LookNodes = [9, 8, 10, 11];

    private readonly AnimationLayer[] _layers = new AnimationLayer[CharacterAnimator.MaxLayers];
    private readonly Quaternion[] _current = new Quaternion[4];
    private readonly Quaternion[] _previous = new Quaternion[4];
    private uint _blinkRandom = blinkSeed;

    /// <summary>Следующий старт моргания в секундах (cd+432); исходное начальное значение −1.</summary>
    public double BlinkTime { get; private set; } = -1;

    /// <summary>Смена модели сохраняет таймер и последовательность моргания того же объекта.</summary>
    public void CopyBlinkFrom(CharacterPose other)
    {
        BlinkTime = other.BlinkTime;
        _blinkRandom = other._blinkRandom;
    }

    public SkeletonPose Pose { get; } = new(skeleton);

    public Skeleton Skeleton => Pose.Skeleton;

    /// <summary>The body matrix of the last evaluation: its heading and its place.</summary>
    public Matrix4x4 Body { get; private set; } = Matrix4x4.Identity;

    /// <summary>
    /// The pose at <paramref name="fraction"/> of the tick for an object placed at
    /// <paramref name="placement"/> (its matrix between the ticks, which also carries the look).
    /// <paramref name="timeOffset"/> опережает анимацию в секундах, без экстраполяции тела и взгляда.
    /// </summary>
    public void Evaluate(IAnimationSource source, CharacterAnimator animator, in ObjectCore core, in CharacterState state, in Matrix4x4 placement, float fraction, float timeOffset = 0, float? speechAmplitude = null)
    {
        Body = BodyMatrix(animator, core, state, placement, fraction);
        var count = animator.Layers(source, fraction, placement.M43, state.AnimationTimeScale, _layers, timeOffset);
        Pose.ClearTurns();
        if (CharacterStep.AnimationStateOf(core) != 6 && Skeleton.Nodes.Count > 11)
        {
            TurnToLook(animator, core, state, placement, fraction);
        }

        if ((state.Options & CharacterOptions.NoBlink) == 0)
        {
            TurnEyelids(core, animator.Clock * 0.05, fraction, timeOffset);
        }

        if (speechAmplitude is { } amplitude && Skeleton.Nodes.Count > 24 && (state.Options & CharacterOptions.NoBlink) == 0)
        {
            Pose.Turn(24, Matrix4x4.CreateRotationY(JawTurns(state.JawBase, state.JawScale, amplitude) * MathF.Tau));
        }
        Pose.Evaluate(_layers.AsSpan(0, count), Body);
    }

    /// <summary>
    /// Where an item in hand is (10132540): its grip, point 0 of its own skeleton, at the character's
    /// attach point <paramref name="point"/> on node <paramref name="node"/>, turned by ATTACHANGLES.
    /// Null for a node or a point the skeleton lacks.
    /// </summary>
    public Matrix4x4? ItemMatrix(int node, int point, Vector3 grip, float turnsY, float turnsZ)
    {
        if ((uint)node >= (uint)Pose.Matrices.Length)
        {
            return null;
        }

        var attach = (uint)point < (uint)Skeleton.AttachPoints.Count ? Skeleton.AttachPoints[point] : Vector3.Zero;
        return Skinning.AttachMatrix(Pose.Matrices[node], attach, grip, turnsY, turnsZ);
    }

    /// <summary>Р15: оба коэффициента челюсти заданы в градусах, результат в оборотах.</summary>
    public static float JawTurns(sbyte basis, sbyte scale, float amplitude) => (basis + (scale * Math.Clamp(amplitude, 0, 1))) / 360f;

    // GC1013BBDA–1013BD7B: NOBLINK уже проверен; мёртвый держит веки закрытыми.
    // rand() — исходный MSVC LCG, отдельный косметический поток на объект вместо общей статики.
    private void TurnEyelids(in ObjectCore core, double tickTime, float fraction, float timeOffset)
    {
        var elapsedTime = (fraction * 0.05) + tickTime + timeOffset - BlinkTime;
        var elapsed = (float)elapsedTime;
        if ((core.Flags & CharacterFlags.Dead) != 0)
        {
            elapsed = 0.1f;
        }
        else if (elapsedTime > (double)0.2f)
        {
            _blinkRandom = unchecked((_blinkRandom * 214013) + 2531011);
            var random = (_blinkRandom >> 16) & 0x7FFF;
            BlinkTime = (random * (double)BitConverter.Int32BitsToSingle(0x38000100) * 6) + tickTime + 4;
            return;
        }
        else if (elapsed <= 0)
        {
            return;
        }

        if (Skeleton.Nodes.Count > 23)
        {
            var turns = (float)((1 - (2 * Math.Abs((elapsed * 5.0) - 0.5))) * (double)0.3f);
            var angle = turns * (2 * Math.PI);
            var rotation = Matrix4x4.Identity;
            rotation.M11 = rotation.M33 = (float)Math.Cos(angle);
            rotation.M13 = -(float)Math.Sin(angle);
            rotation.M31 = -rotation.M13;
            Pose.Turn(22, rotation);
            Pose.Turn(23, rotation);
        }
    }

    // 1013AA30: the heading between the two ticks by the short way; dying, the object's own; on a
    // ladder, facing the wall. The place is the object's between the ticks.
    private static Matrix4x4 BodyMatrix(CharacterAnimator animator, in ObjectCore core, in CharacterState state, in Matrix4x4 placement, float fraction)
    {
        float yaw;
        if (CharacterStep.AnimationStateOf(core) == 6)
        {
            yaw = -EngineAngles.Turns(placement.M11, placement.M12);
        }
        else if (CharacterStep.ControlModeOf(core) == ControlMode.Ladder)
        {
            var angle = Math.Acos(Math.Clamp(-state.LadderPlane.X, -1, 1));
            if (-state.LadderPlane.Y > 0)
            {
                angle = (2 * Math.PI) - angle;
            }

            yaw = CharacterAnimator.WrapHalf((float)(angle * 0.1591549430918953));
        }
        else
        {
            var current = CharacterAnimator.Fraction(CharacterAnimator.WrapHalf(animator.BodyYaw));
            var previous = CharacterAnimator.Fraction(animator.PreviousBodyYaw);
            if (MathF.Abs(previous - current) > 0.5f)
            {
                if (previous >= current)
                {
                    current += 1;
                }
                else
                {
                    previous += 1;
                }
            }

            yaw = ((current - previous) * fraction) + previous;
        }

        var body = Matrix4x4.Identity;
        if (CharacterStep.AnimationStateOf(core) != 6 && CharacterStep.ControlModeOf(core) != ControlMode.Ladder
            && (state.Options & CharacterOptions.Flyer) != 0)
        {
            EngineAngles.TurnY(ref body, Between(animator.PreviousBodyPitch, animator.BodyPitch, fraction));
            EngineAngles.TurnX(ref body, Between(animator.PreviousBodyRoll, animator.BodyRoll, fraction));
        }
        EngineAngles.TurnZ(ref body, yaw);
        body.Translation = placement.Translation;
        return body;
    }

    // GC1013AA30: каждый угол интерполируется по короткой дуге независимо.
    private static float Between(float previous, float current, float fraction)
    {
        current = CharacterAnimator.Fraction(CharacterAnimator.WrapHalf(current));
        previous = CharacterAnimator.Fraction(previous);
        if (MathF.Abs(previous - current) > 0.5f)
        {
            if (previous >= current) { current += 1; }
            else { previous += 1; }
        }
        return (float)((((double)current - previous) * fraction) + previous);
    }

    // 1013B170: the look relative to the body turns the spine and the head as the look mode says —
    // 0: the waist and the chest a quarter of its heading each, the neck and the head half of the
    // rest each; 1: the waist and the chest half of it each (aiming); 3: the neck and the head half
    // each; 2: nothing (the ladder). A change of mode blends from the old one.
    private void TurnToLook(CharacterAnimator animator, in ObjectCore core, in CharacterState state, in Matrix4x4 placement, float fraction)
    {
        var look = EngineAngles.FromMatrix(placement);
        if (CharacterStep.NormalisesInput(core, state))
        {
            look.Y = Math.Clamp(look.Y, -LookPitch, LookPitch);
        }

        var unturn = Matrix4x4.Transpose(Rotation(Body));
        var full = Rotation(EngineAngles.Matrix(look)) * unturn;
        var heading = Rotation(EngineAngles.Matrix(new Vector3(0, 0, look.Z))) * unturn;
        Turns(animator.LookMode, full, heading, _current);
        if (animator.LookBlend > 0)
        {
            Turns(animator.PreviousLookMode, full, heading, _previous);
            var weight = CharacterAnimator.Smooth(MathF.Max(0, animator.LookBlend - (fraction * 0.35f)));
            for (var i = 0; i < _current.Length; i++)
            {
                _current[i] = Quaternion.Slerp(_current[i], _previous[i], weight);
            }
        }

        for (var i = 0; i < LookNodes.Length; i++)
        {
            if (_current[i] != Quaternion.Identity)
            {
                Pose.Turn(LookNodes[i], Matrix4x4.CreateFromQuaternion(_current[i]));
            }
        }
    }

    private static void Turns(int mode, in Matrix4x4 full, in Matrix4x4 heading, Quaternion[] turns)
    {
        turns.AsSpan().Fill(Quaternion.Identity);
        switch (mode)
        {
            case 0:
                var yaw = Quaternion.CreateFromRotationMatrix(heading);
                turns[0] = turns[1] = Quaternion.Slerp(Quaternion.Identity, yaw, 0.25f);
                var half = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(Quaternion.Identity, yaw, 0.5f));
                var rest = full * Matrix4x4.Transpose(half);
                turns[2] = turns[3] = Quaternion.Slerp(Quaternion.Identity, Quaternion.CreateFromRotationMatrix(rest), 0.5f);
                break;
            case 1:
                turns[0] = turns[1] = Quaternion.Slerp(Quaternion.Identity, Quaternion.CreateFromRotationMatrix(full), 0.5f);
                break;
            case 3:
                turns[2] = turns[3] = Quaternion.Slerp(Quaternion.Identity, Quaternion.CreateFromRotationMatrix(full), 0.5f);
                break;
        }
    }

    private static Matrix4x4 Rotation(Matrix4x4 matrix)
    {
        matrix.Translation = Vector3.Zero;
        return matrix;
    }
}
