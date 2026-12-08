using System.Numerics;
using Reclave.Formats.Animations;

namespace Reclave.Game.Characters;

/// <summary>
/// Angles as the game keeps them: turns (1.0 = 360°), a view as (x, pitch, yaw) — pitch up is
/// positive, yaw turns +X towards −Y — and the matrices the game builds from them by turning a
/// matrix's rows about X, Y and Z in that order (GameClasses.dll 1002F1F0, 1002F280, 1002F310,
/// 1002F8B0). Row vectors, as the engine's.
/// </summary>
public static class EngineAngles
{
    private const double TwoPi = 6.2831855;

    /// <summary>
    /// The angle of (x, y) in turns from −1/8 up to 7/8 (1002E990, the octant atan2 MXR has too): a
    /// vector just below +X is slightly negative.
    /// </summary>
    public static float Turns(float x, float y) => EngineRotation.AngleTurns(x, y);

    /// <summary>
    /// The view angles a matrix looks along (10152C50 over 10152CC0): x 0, the pitch of its X axis
    /// in (−0.5, 0.5], the yaw 1 − the turn of its X axis in the plane (up to 9/8).
    /// </summary>
    public static Vector3 FromMatrix(in Matrix4x4 matrix)
    {
        var x = new Vector3(matrix.M11, matrix.M12, matrix.M13);
        var yaw = 1f - Turns(x.X, x.Y);
        var pitch = Turns(MathF.Sqrt((x.Y * x.Y) + (x.X * x.X)), x.Z);
        if (pitch > 0.5f)
        {
            pitch -= 1;
        }

        return new Vector3(0, pitch, yaw);
    }

    /// <summary>The rotation of view angles: identity turned about X, then Y, then Z (1002F8B0, order 0).</summary>
    public static Matrix4x4 Matrix(Vector3 angles)
    {
        var m = Matrix4x4.Identity;
        TurnX(ref m, angles.X);
        TurnY(ref m, angles.Y);
        TurnZ(ref m, angles.Z);
        return m;
    }

    /// <summary>Turns a matrix's rows about X by <paramref name="turns"/> (1002F1F0).</summary>
    public static void TurnX(ref Matrix4x4 m, float turns)
    {
        var angle = turns * TwoPi;
        var s = (float)Math.Sin(angle);
        var c = (float)Math.Cos(angle);
        (m.M12, m.M13) = ((c * m.M12) + (s * m.M13), (c * m.M13) - (s * m.M12));
        (m.M22, m.M23) = ((c * m.M22) + (s * m.M23), (c * m.M23) - (s * m.M22));
        (m.M32, m.M33) = ((c * m.M32) + (s * m.M33), (c * m.M33) - (s * m.M32));
    }

    /// <summary>Turns a matrix's rows about Y by <paramref name="turns"/> (1002F280): up for a positive pitch.</summary>
    public static void TurnY(ref Matrix4x4 m, float turns)
    {
        var angle = turns * TwoPi;
        var s = -(float)Math.Sin(angle);
        var c = (float)Math.Cos(angle);
        (m.M11, m.M13) = ((c * m.M11) + (s * m.M13), (c * m.M13) - (s * m.M11));
        (m.M21, m.M23) = ((c * m.M21) + (s * m.M23), (c * m.M23) - (s * m.M21));
        (m.M31, m.M33) = ((c * m.M31) + (s * m.M33), (c * m.M33) - (s * m.M31));
    }

    /// <summary>Turns a matrix's rows about Z by <paramref name="turns"/> (1002F310): +X towards −Y.</summary>
    public static void TurnZ(ref Matrix4x4 m, float turns)
    {
        var angle = turns * TwoPi;
        var s = (float)Math.Sin(angle);
        var c = (float)Math.Cos(angle);
        (m.M11, m.M12) = ((c * m.M11) + (s * m.M12), (c * m.M12) - (s * m.M11));
        (m.M21, m.M22) = ((c * m.M21) + (s * m.M22), (c * m.M22) - (s * m.M21));
        (m.M31, m.M32) = ((c * m.M31) + (s * m.M32), (c * m.M32) - (s * m.M31));
    }

    /// <summary>A vector's length, 0 for none, as the game's normalize leaves it (100161C0).</summary>
    public static Vector3 Normalize(Vector3 v)
    {
        var length = MathF.Sqrt((v.Z * v.Z) + (v.Y * v.Y) + (v.X * v.X));
        return length == 0 ? Vector3.Zero : v * (1 / length);
    }

    /// <summary>|v| as the game computes it (10016170).</summary>
    public static float Length(Vector3 v) => MathF.Sqrt((v.Z * v.Z) + (v.Y * v.Y) + (v.X * v.X));

    /// <summary>x clamped to [0, 1] the game's way: (|x| − |x − 1| + 1) / 2.</summary>
    public static float Clamp01(float x) => (MathF.Abs(x) - MathF.Abs(x - 1) + 1) * 0.5f;
}
