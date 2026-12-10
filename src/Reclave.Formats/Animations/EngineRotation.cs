using System.Numerics;

namespace Reclave.Formats.Animations;

/// <summary>
/// Quaternion and matrix helpers the way MXR.dll computes them. Matrices take row vectors
/// (p' = p · M), as the engine's and System.Numerics' do, but the engine's matrix of a quaternion
/// is the transpose of <see cref="Matrix4x4.CreateFromQuaternion"/>: it rotates by the conjugate.
/// Quaternions are (x, y, z, w). See analysis/formats/xsa.md.
/// </summary>
public static class EngineRotation
{
    /// <summary>CQuat::CreateMatrix (MXR.dll 100227A0): the rotation part, no translation.</summary>
    public static Matrix4x4 ToMatrix(Quaternion q)
    {
        float x2 = q.X + q.X, y2 = q.Y + q.Y, z2 = q.Z + q.Z;
        float wx = x2 * q.W, wy = y2 * q.W, wz = z2 * q.W;
        float xx = x2 * q.X, xy = y2 * q.X, xz = z2 * q.X;
        float yy = y2 * q.Y, yz = z2 * q.Y, zz = z2 * q.Z;
        return new Matrix4x4(
            1 - (zz + yy), xy - wz, xz + wy, 0,
            xy + wz, 1 - (zz + xx), yz - wx, 0,
            xz - wy, yz + wx, 1 - (yy + xx), 0,
            0, 0, 0, 1);
    }

    /// <summary>CQuat::Create from a matrix (MXR.dll 100225D0); the inverse of <see cref="ToMatrix"/>.</summary>
    public static Quaternion FromMatrix(in Matrix4x4 m)
    {
        var trace = m.M11 + m.M22 + m.M33;
        if (trace > 0)
        {
            var r = MathF.Sqrt(trace + 1);
            var f = 0.5f / r;
            return new Quaternion((m.M32 - m.M23) * f, (m.M13 - m.M31) * f, (m.M21 - m.M12) * f, 0.5f * r);
        }

        // The largest diagonal element i picks the formula; (i, j, k) is (0, 1, 2), (1, 2, 0) or (2, 0, 1).
        var i = m.M22 > m.M11 ? 1 : 0;
        if (m.M33 > Element(m, i, i))
        {
            i = 2;
        }

        var j = (i + 1) % 3;
        var k = (i + 2) % 3;
        var root = MathF.Sqrt(Element(m, i, i) - (Element(m, k, k) + Element(m, j, j)) + 1);
        var scale = 0.5f / root;
        Span<float> v = stackalloc float[3];
        v[i] = 0.5f * root;
        v[j] = (Element(m, j, i) + Element(m, i, j)) * scale;
        v[k] = (Element(m, k, i) + Element(m, i, k)) * scale;
        return new Quaternion(v[0], v[1], v[2], (Element(m, k, j) - Element(m, j, k)) * scale);
    }

    /// <summary>
    /// A rotation stored as three angles in turns (key formats 2 to 4, MXR.dll 1001E730): the
    /// matrix Rx·Ry·Rz (100244B0) with Rx = [[1,0,0],[0,c,−s],[0,s,c]], Ry = [[c,0,s],[0,1,0],[−s,0,c]],
    /// Rz = [[c,−s,0],[s,c,0],[0,0,1]], as a quaternion with w ≥ 0.
    /// </summary>
    public static Quaternion FromAngles(float x, float y, float z)
    {
        var (sx, cx) = SinCos(x);
        var (sy, cy) = SinCos(y);
        var (sz, cz) = SinCos(z);
        var rx = new Matrix4x4(1, 0, 0, 0, 0, cx, -sx, 0, 0, sx, cx, 0, 0, 0, 0, 1);
        var ry = new Matrix4x4(cy, 0, sy, 0, 0, 1, 0, 0, -sy, 0, cy, 0, 0, 0, 0, 1);
        var rz = new Matrix4x4(cz, -sz, 0, 0, sz, cz, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        var q = FromMatrix(rx * ry * rz);
        return q.W < 0 ? Quaternion.Negate(q) : q;
    }

    /// <summary>The Hamilton product a ⊗ b (MXR.dll 1002FBE0); its matrix is ToMatrix(a) · ToMatrix(b).</summary>
    public static Quaternion Multiply(Quaternion a, Quaternion b) => new(
        (b.W * a.X) + (a.W * b.X) + (a.Y * b.Z) - (a.Z * b.Y),
        (a.W * b.Y) + (a.Z * b.X) + (b.W * a.Y) - (a.X * b.Z),
        (a.W * b.Z) + (b.W * a.Z) + (b.Y * a.X) - (b.X * a.Y),
        (a.W * b.W) - (b.X * a.X) - (b.Y * a.Y) - (a.Z * b.Z));

    /// <summary>
    /// Normalized lerp (MXR.dll 100237E0). With a negative dot product the engine returns
    /// (b + a)·t − a, the negation of the usual hemisphere-corrected blend: the same rotation.
    /// </summary>
    public static Quaternion NLerp(Quaternion a, Quaternion b, float t)
    {
        var blend = Quaternion.Dot(a, b) < 0 ? ((b + a) * t) - a : ((b - a) * t) + a;
        var length = MathF.Sqrt(Quaternion.Dot(blend, blend));
        return length != 0 ? blend * (1 / length) : blend;
    }

    /// <summary>
    /// Angle of the vector (x, y) in turns, from −1/8 up to 7/8 (MXR.dll 100229F0, an atan2 built
    /// from octants). A zero vector has the angle 0: the original divides 0 by 0 there, and the NaN
    /// became the yaw of a character whose X axis is vertical (ReviewV11 W11-1).
    /// </summary>
    public static float AngleTurns(float x, float y)
    {
        if (x == 0 && y == 0) { return 0; }
        float ax = MathF.Abs(x), ay = MathF.Abs(y);
        const float ToTurns = 0.1591549430918953f;
        if (ax > ay)
        {
            var r = MathF.Atan(ay / ax) * ToTurns;
            return x > 0 ? (y >= 0 ? r : -r) : (y >= 0 ? 0.5f - r : r + 0.5f);
        }

        var s = MathF.Atan(ax / ay) * ToTurns;
        return y > 0 ? (x >= 0 ? 0.25f - s : s + 0.25f) : (x >= 0 ? s + 0.75f : 0.75f - s);
    }

    private static (float Sin, float Cos) SinCos(float turns) => MathF.SinCos(turns * 2 * MathF.PI);

    private static float Element(in Matrix4x4 m, int row, int column) => (row, column) switch
    {
        (0, 0) => m.M11,
        (0, 1) => m.M12,
        (0, 2) => m.M13,
        (1, 0) => m.M21,
        (1, 1) => m.M22,
        (1, 2) => m.M23,
        (2, 0) => m.M31,
        (2, 1) => m.M32,
        _ => m.M33,
    };
}
