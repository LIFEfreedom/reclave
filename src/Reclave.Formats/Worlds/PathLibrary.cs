using System.Buffers.Binary;
using System.Numerics;

namespace Reclave.Formats.Worlds;

/// <summary>A key of a baked path: seconds from the start of its sequence, a world position and a rotation.</summary>
public readonly record struct PathKey(float Time, Vector3 Position, Quaternion Rotation);

/// <summary>
/// The baked paths of one object (an element of a world's path record, CWO_PosHistory,
/// GameClasses.dll 10023420; analysis/formats/paths.md): sequences of keys the object plays by
/// number.
/// </summary>
public sealed class PathElement
{
    public PathElement(IReadOnlyList<IReadOnlyList<PathKey>> sequences)
    {
        Sequences = sequences;
    }

    public IReadOnlyList<IReadOnlyList<PathKey>> Sequences { get; }

    /// <summary>The time of the sequence's last key (10023230); −1 for no such sequence.</summary>
    public float Duration(int sequence) =>
        sequence >= 0 && sequence < Sequences.Count && Sequences[sequence].Count > 0 ? Sequences[sequence][^1].Time : -1;

    /// <summary>Консервативные границы позиции: ключи и управляющие точки кубической кривой.</summary>
    public (Vector3 Min, Vector3 Max)? PositionBounds(int sequence, bool loop, int type)
    {
        if (sequence < 0 || sequence >= Sequences.Count || Sequences[sequence].Count == 0) return null;
        var keys = Sequences[sequence];
        var min = keys[0].Position;
        var max = min;
        void Include(Vector3 p) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        for (var i = 0; i < keys.Count; i++)
        {
            Include(keys[i].Position);
            if (type != 1 || i == keys.Count - 1) continue;
            var previous = i == 0 ? (loop ? keys.Count - 2 : 0) : i - 1;
            var after = i + 2 < keys.Count ? i + 2 : (loop ? 1 : keys.Count - 1);
            var d1 = Interval(keys, i);
            var t1 = (keys[i].Position - keys[previous].Position) * (d1 / Interval(keys, previous) * 0.5f)
                + (keys[i + 1].Position - keys[i].Position) * 0.5f;
            var t2 = (keys[i + 1].Position - keys[i].Position) * 0.5f
                + (keys[after].Position - keys[i + 1].Position) * (d1 / Interval(keys, i + 1) * 0.5f);
            if (!float.IsFinite(t1.LengthSquared()) || !float.IsFinite(t2.LengthSquared())) continue;
            Include(keys[i].Position + t1 / 3);
            Include(keys[i + 1].Position - t2 / 3);
        }
        return (min, max);
    }

    /// <summary>
    /// The matrix of a sequence at <paramref name="time"/> seconds (100235D0): none for a sequence
    /// without keys; key 0 for one key whatever the time; in a loop the time goes modulo the
    /// duration (truncating); the working key is the last one no later than time + 0.001, and past
    /// the last key by 0.001 the last key holds. <paramref name="type"/> 0 interpolates linearly
    /// (the rotation along the short arc, normalized), 1 by Hermite splines, 2 steps from key to key.
    /// Rotations are the engine's (see <see cref="RotationMatrix"/>).
    /// </summary>
    public bool Evaluate(int sequence, float time, bool loop, int type, out Matrix4x4 matrix)
    {
        matrix = Matrix4x4.Identity;
        if (sequence < 0 || sequence >= Sequences.Count || Sequences[sequence].Count == 0)
        {
            return false;
        }

        var keys = Sequences[sequence];
        var n = keys.Count;
        if (n == 1)
        {
            matrix = Pose(keys[0].Rotation, keys[0].Position);
            return true;
        }

        if (loop && keys[^1].Time > 0)
        {
            var duration = keys[^1].Time;
            time -= (float)(long)(time / duration) * duration;
        }

        var i = KeyAt(keys, time);
        if (i >= n)
        {
            matrix = Pose(keys[^1].Rotation, keys[^1].Position);
            return true;
        }

        switch (type)
        {
            case 0:
            {
                var i0 = Math.Clamp(i, 0, n - 1);
                var i1 = Math.Min(Math.Max(i + 1, 0), n - 1);
                var s = (time - keys[i0].Time) / Interval(keys, i);
                var rotation = Nlerp(keys[i0].Rotation, keys[i1].Rotation, s);
                var position = ((keys[i1].Position - keys[i0].Position) * s) + keys[i0].Position;
                matrix = Pose(rotation, position);
                return true;
            }

            case 1:
            {
                int previous = i - 1, next = i + 1, after = i + 2;
                if (loop)
                {
                    previous = previous < 0 ? previous + n - 1 : previous;
                    // ReviewV9 F9-9: before the first key (i = −1) of a two-key loop one turn leaves
                    // −1, so the key before wraps twice, as the key after does.
                    previous = previous < 0 ? previous + n - 1 : previous;
                    next = next > n - 1 ? next + 1 - n : next;
                    after = after > n - 1 ? after + 1 - n : after;
                    after = after > n - 1 ? after + 1 - n : after;
                }
                else
                {
                    previous = Math.Max(previous, 0);
                    next = Math.Min(next, n - 1);
                    after = Math.Min(after, n - 1);
                }

                var at = Math.Max(i, 0);
                var d0 = Interval(keys, previous);
                var d1 = Interval(keys, i);
                var d2 = Interval(keys, next);
                var s = (time - keys[at].Time) / d1;
                var position = Hermite(keys[previous].Position, keys[at].Position, keys[next].Position, keys[after].Position, s, d0, d1, d2);
                var q0 = keys[at].Rotation;
                var qp = Hemisphere(keys[previous].Rotation, q0);
                var q1 = Hemisphere(keys[next].Rotation, q0);
                var q2 = Hemisphere(keys[after].Rotation, q1);
                var rotation = Hermite(qp, q0, q1, q2, s, d0, d1, d2);
                var length = rotation.Length();
                matrix = Pose(length == 0 ? rotation : rotation * (1 / length), position);
                return true;
            }

            default:
            {
                var at = Math.Clamp(i, 0, n - 1);
                matrix = Pose(keys[at].Rotation, keys[at].Position);
                return true;
            }
        }
    }

    /// <summary>
    /// The engine's rotation of a quaternion (10020220): the standard column-vector matrix stored by
    /// rows, used with row vectors — the transpose of Matrix4x4.CreateFromQuaternion.
    /// </summary>
    public static Matrix4x4 RotationMatrix(Quaternion q)
    {
        float x2 = q.X + q.X, y2 = q.Y + q.Y, z2 = q.Z + q.Z;
        float xw = x2 * q.W, yw = y2 * q.W, zw = z2 * q.W;
        float xx = x2 * q.X, xy = y2 * q.X, xz = z2 * q.X;
        float yy = y2 * q.Y, yz = z2 * q.Y, zz = z2 * q.Z;
        return new Matrix4x4(
            1 - (zz + yy), xy - zw, xz + yw, 0,
            xy + zw, 1 - (zz + xx), yz - xw, 0,
            xz - yw, yz + xw, 1 - (yy + xx), 0,
            0, 0, 0, 1);
    }

    private static Matrix4x4 Pose(Quaternion rotation, Vector3 position)
    {
        var matrix = RotationMatrix(rotation);
        matrix.Translation = position;
        return matrix;
    }

    // The last key no later than time + 0.001, the time first no earlier than 0 (100232A0); n when
    // the time is past the last key by 0.001.
    private static int KeyAt(IReadOnlyList<PathKey> keys, float time)
    {
        time = MathF.Max(time, 0);
        for (var k = 0; k < keys.Count; k++)
        {
            if (time + 0.001 < keys[k].Time)
            {
                return k - 1;
            }
        }

        return keys[^1].Time <= time - 0.001 ? keys.Count : keys.Count - 1;
    }

    // The length of interval k (10023380): the last key uses the one before; k < 0 is 0.1.
    private static float Interval(IReadOnlyList<PathKey> keys, int k)
    {
        if (k < 0)
        {
            return 0.1f;
        }

        var n = keys.Count;
        return keys[Math.Min(k + 1, n - 1)].Time - keys[Math.Min(k, n - 2)].Time;
    }

    // Normalized linear interpolation along the short arc (10024940).
    private static Quaternion Nlerp(Quaternion q0, Quaternion q1, float s)
    {
        var q = Quaternion.Dot(q0, q1) < 0 ? ((q1 + q0) * s) - q0 : ((q1 - q0) * s) + q0;
        var length = q.Length();
        return length == 0 ? q : q * (1 / length);
    }

    private static Quaternion Hemisphere(Quaternion q, Quaternion near) => Quaternion.Dot(q, near) < 0 ? -q : q;

    // Hermite spline between p1 and p2 (100242E0): tangents are half the neighbouring speeds scaled
    // to the current interval.
    private static Vector3 Hermite(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float s, float d0, float d1, float d2)
    {
        var t1 = ((p1 - p0) * (d1 / d0 * 0.5f)) + ((p2 - p1) * 0.5f);
        var t2 = ((p2 - p1) * 0.5f) + ((p3 - p2) * (d1 / d2 * 0.5f));
        var c2 = ((p2 - p1) * 3) - (t1 + t1) - t2;
        return ((c2 + c2 + t1 - t2) * (-0.33333334f * s * s * s)) + (t1 * s) + (c2 * (s * s)) + p1;
    }

    // The same per component of the quaternions (10024A50).
    private static Quaternion Hermite(Quaternion p0, Quaternion p1, Quaternion p2, Quaternion p3, float s, float d0, float d1, float d2)
    {
        var t1 = ((p1 - p0) * (d1 / d0 * 0.5f)) + ((p2 - p1) * 0.5f);
        var t2 = ((p2 - p1) * 0.5f) + ((p3 - p2) * (d1 / d2 * 0.5f));
        var c2 = ((p2 - p1) * 3) - (t1 + t1) - t2;
        return ((c2 + c2 + t1 - t2) * (-0.33333334f * s * s * s)) + (t1 * s) + (c2 * (s * s)) + p1;
    }
}

/// <summary>
/// A world's path record, <c>RESOURCES/RESOURCE</c> (CWRes_XWResource, GameWorld.dll 1008FAF0;
/// analysis/formats/paths.md): version 1000, then elements by number.
/// </summary>
public sealed class PathLibrary
{
    public const int Version = 1000;

    private PathLibrary(PathElement?[] elements)
    {
        Elements = elements;
    }

    /// <summary>Elements by number (RESOURCEDATA); null where an element has no sequences.</summary>
    public IReadOnlyList<PathElement?> Elements { get; }

    public PathElement? this[int element] => element >= 0 && element < Elements.Count ? Elements[element] : null;

    /// <exception cref="InvalidDataException">The record is malformed.</exception>
    public static PathLibrary Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || BinaryPrimitives.ReadInt32LittleEndian(data) != Version)
        {
            throw new InvalidDataException("Not a path record of version 1000.");
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        if (count < 0 || 8 + (count * 4L) > data.Length)
        {
            throw new InvalidDataException($"Invalid path element count {count}.");
        }

        // ReviewV3 F-1: element regions are strictly increasing and disjoint, as in the data.
        // Shared offsets would reparse the same keys per element (L²/16 held memory, OOM past
        // the InvalidDataException catch in World.Paths); disjoint regions keep parsing linear.
        var elements = new PathElement?[count];
        var end = 0L;
        for (var e = 0; e < count; e++)
        {
            var offset = BinaryPrimitives.ReadInt32LittleEndian(data[(8 + (e * 4))..]);
            if (offset < 0 || (long)offset + 12 > data.Length)
            {
                throw new InvalidDataException($"Path element {e} at {offset} is outside the record.");
            }

            if (offset < end)
            {
                throw new InvalidDataException($"Path element {e} at {offset} overlaps element {e - 1}.");
            }

            elements[e] = ReadElement(data, offset);
            end = offset + 4L + BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
        }

        return new PathLibrary(elements);
    }

    private static PathElement ReadElement(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || (long)offset + 12 > data.Length)
        {
            throw new InvalidDataException($"Path element at {offset} is outside the record.");
        }

        var size = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
        if (size < 8 || (long)size > data.Length - offset - 4)
        {
            throw new InvalidDataException($"Path element at {offset} has size {size} outside the record.");
        }

        var body = data.Slice(offset + 4, size);
        if (BinaryPrimitives.ReadInt32LittleEndian(body) != Version)
        {
            throw new InvalidDataException($"Path element at {offset} is not of version 1000.");
        }

        var sequenceCount = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
        if (sequenceCount < 0 || sequenceCount > (body.Length - 8) / 4)
        {
            throw new InvalidDataException($"Path element at {offset} has {sequenceCount} sequences for {body.Length} bytes.");
        }

        var at = 8;
        var sequences = new List<IReadOnlyList<PathKey>>(sequenceCount);
        for (var s = 0; s < sequenceCount; s++)
        {
            if (at + 4 > body.Length)
            {
                throw new InvalidDataException($"Path sequence {s} at {offset} runs past its element.");
            }

            var keyCount = BinaryPrimitives.ReadInt32LittleEndian(body[at..]);
            at += 4;
            if (keyCount < 0 || at + (keyCount * 32L) > body.Length)
            {
                throw new InvalidDataException($"Path sequence {s} at {offset} runs past its element.");
            }

            var keys = new PathKey[keyCount];
            for (var k = 0; k < keyCount; k++)
            {
                var key = body.Slice(at, 32);
                keys[k] = new PathKey(
                    Single(key, 0),
                    new Vector3(Single(key, 4), Single(key, 8), Single(key, 12)),
                    new Quaternion(Single(key, 16), Single(key, 20), Single(key, 24), Single(key, 28)));
                at += 32;
            }

            sequences.Add(keys);
        }

        return new PathElement(sequences);
    }

    private static float Single(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadSingleLittleEndian(data[at..]);
}
