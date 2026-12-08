using System.Numerics;
using Reclave.Engine.Client;

namespace Reclave.Rendering;

/// <summary>
/// The emitter's matrix history of a Particles system per carrier and slot, the original's
/// CModelHistory2 (GameClasses.dll 10112530, 0x488 bytes; analysis/work/stage57/research-particles.md
/// §4): a ring of 20 records — position, rotation as a quaternion, time, the step's displacement and
/// the carrier's flag — written once a client tick by the carrier (10112650) and every frame by the
/// drawing (1011E060 → 100E9ED0), read at a particle's time of birth. A new record is made when the
/// time has moved on by more than <see cref="Step"/> (the life / 15), otherwise the newest is
/// overwritten. Also keeps the box of its positions in the axes of the newest matrix (+1124).
/// </summary>
public sealed class ParticleHistory : IModelInstance
{
    /// <summary>Records in the ring.</summary>
    public const int Capacity = 20;

    private readonly ParticlesModel? _model;
    private readonly Record[] _records = new Record[Capacity];
    private Matrix4x4 _inverse;
    private Vector3 _boxMin;
    private Vector3 _boxMax;
    private bool _boxDirty;

    // +1152, +1156: the head the last comparison saw and how many heads in a row were the same.
    private int _lastHead;
    private int _same;

    /// <summary>A history of a model with a record step (+144); the model's slot 31 shapes the carrier's matrix and time.</summary>
    public ParticleHistory(float step, ParticlesModel? model = null)
    {
        Step = step;
        _model = model;
        for (var i = 0; i < Capacity; i++)
        {
            _records[i].Rotation = Quaternion.Identity;
        }

        Reset();
    }

    /// <summary>+144: the time between records.</summary>
    public float Step { get; set; }

    /// <summary>+1112: the newest record, −1 for none.</summary>
    public int Head { get; private set; }

    /// <summary>+1116: the oldest record.</summary>
    public int Tail { get; private set; }

    /// <summary>+1120: records kept.</summary>
    public int Count { get; private set; }

    /// <summary>+1124…+1147: the box of the positions in the newest matrix's axes; empty (0) after a reset until a record is made.</summary>
    public (Vector3 Min, Vector3 Max) Box => _boxDirty ? (Vector3.Zero, Vector3.Zero) : (_boxMin, _boxMax);

    /// <summary>A record by its place in the ring.</summary>
    public ref readonly Record this[int index] => ref _records[index];

    /// <summary>
    /// 10112650: a client tick of the carrier — the matrix and the whole ticks' time (· 0.05) through the
    /// model's slot 31 (<see cref="ParticlesModel.Shape"/>), then a record with the carrier's flag.
    /// Without a carrier object nothing is written.
    /// </summary>
    public void Refresh(in ModelInstanceRefresh refresh)
    {
        if (refresh.Owner is null || refresh.Count == 0)
        {
            return;
        }

        var matrix = refresh.Matrix;
        var time = (float)(refresh.Ticks * (double)0.05f);
        _model?.Shape(ref matrix, ref time);
        Push(matrix, time, refresh.Flags, insertStart: true);
    }

    public void Dispose()
    {
    }

    /// <summary>
    /// 100E9ED0: records the emitter's <paramref name="matrix"/> at <paramref name="time"/> with the
    /// carrier's <paramref name="flag"/>. The ring starts again when the time runs back past its oldest
    /// record, its oldest is newer than its newest, or the time lies more than 0.2 s before its newest;
    /// an empty ring first gets the matrix at time 0 (with <paramref name="insertStart"/>). Then a new
    /// record when the time is more than the step past the record before the newest — the newest is
    /// stamped with the time and kept — else the newest is overwritten.
    /// </summary>
    public void Push(in Matrix4x4 matrix, float time, uint flag, bool insertStart = true)
    {
        if (Count > 1 && _records[Tail].Time > time)
        {
            Reset();
        }

        if (Count > 1 && _records[Tail].Time > _records[Head].Time)
        {
            Reset();
        }

        if (Count > 0 && _records[Head].Time - 0.2 > time)
        {
            Reset();
        }

        if (Count == 0 && time > 0 && insertStart)
        {
            Push(matrix, 0, flag, insertStart: false);
        }

        _inverse = InverseOrthonormal(matrix);
        if (Count < 2)
        {
            Head = (Head + 1) % Capacity;
            Count++;
            ref var record = ref _records[Head];
            record.Position = matrix.Translation;
            record.Rotation = ToQuaternion(matrix);
            record.Time = time;
            record.Velocity = Vector3.Zero;
            record.Flag = flag;
            AddToBox(record.Position);
            Tail = Head - Count + 1;
            if (Tail < 0)
            {
                Tail += Capacity;
            }
        }
        else
        {
            var before = Head - 1 < 0 ? Head - 1 + Capacity : Head - 1;
            var elapsed = (float)(time - (double)_records[before].Time);
            if (elapsed > Step)
            {
                var committed = Head;
                _records[committed].Time = time;
                Head = (Head + 1) % Capacity;
                if (Count >= Capacity)
                {
                    _boxDirty = true;
                }
                else
                {
                    Count++;
                    AddToBox(_records[committed].Position);
                }

                Tail = Head - Count + 1;
                if (Tail < 0)
                {
                    Tail += Capacity;
                }
            }

            ref var head = ref _records[Head];
            head.Position = matrix.Translation;
            head.Rotation = ToQuaternion(matrix);
            head.Time = time;
            head.Flag = flag;
            if (Count > 1)
            {
                // The step's displacement: Δp · step / Δt (the original's smoothing term is · 0).
                var scale = (float)(1.0 / ((1.0 / Step) * elapsed));
                head.Velocity = (head.Position - _records[before].Position) * scale;
            }

            if (_boxDirty)
            {
                RebuildBox();
            }

            AddToBox(head.Position);
        }

        if (Head != _lastHead)
        {
            if (_lastHead != -1)
            {
                ref readonly var now = ref _records[Head];
                ref readonly var last = ref _records[_lastHead];
                if (now.Position == last.Position && now.Rotation == last.Rotation)
                {
                    _lastHead = Head;
                    _same++;
                    return;
                }

                _same = 0;
            }

            _lastHead = Head;
        }
    }

    /// <summary>100E9D60: the record at or before <paramref name="time"/>, searching back from the one before the newest.</summary>
    public int Find(float time)
    {
        var index = Head - 1 < 0 ? Head - 1 + Capacity : Head - 1;
        var steps = 1;
        while (_records[index].Time > time && steps < Count)
        {
            index--;
            if (index < 0)
            {
                index += Capacity;
            }

            steps++;
        }

        return index;
    }

    /// <summary>100E9DD0: the carrier's flag at <paramref name="time"/>.</summary>
    public uint FlagAt(float time) => _records[Find(time)].Flag;

    /// <summary>100EA510: the step's displacement at <paramref name="time"/>, between records; the newest once 20 records in a row were the same.</summary>
    public Vector3 VelocityAt(float time)
    {
        if (_same >= Capacity)
        {
            return _records[Head].Velocity;
        }

        var (a, b, w) = Between(time);
        return Lerp(a.Velocity, b.Velocity, w);
    }

    /// <summary>100EA620: the position and the step's displacement at <paramref name="time"/>.</summary>
    public (Vector3 Position, Vector3 Velocity) PositionAt(float time)
    {
        if (_same >= Capacity)
        {
            return (_records[Head].Position, _records[Head].Velocity);
        }

        var (a, b, w) = Between(time);
        return (Lerp(a.Position, b.Position, w), Lerp(a.Velocity, b.Velocity, w));
    }

    /// <summary>100EA7A0: the matrix (nlerp of the rotations) and the step's displacement at <paramref name="time"/>.</summary>
    public (Matrix4x4 Matrix, Vector3 Velocity) MatrixAt(float time)
    {
        if (_same >= Capacity)
        {
            ref readonly var head = ref _records[Head];
            var newest = ToMatrix(head.Rotation);
            newest.Translation = head.Position;
            return (newest, head.Velocity);
        }

        var (a, b, w) = Between(time);
        var matrix = ToMatrix(Nlerp(a.Rotation, b.Rotation, w));
        matrix.Translation = Lerp(a.Position, b.Position, w);
        return (matrix, Lerp(a.Velocity, b.Velocity, w));
    }

    /// <summary>100E9E10: whether the positions of all records are the same (fs hides such a system).</summary>
    public bool IsStill()
    {
        var pairs = Count - 1;
        var newer = Head;
        var older = Head - 1;
        for (var i = 0; i < pairs; i++)
        {
            if (older < 0)
            {
                older += Capacity;
            }

            if (_records[older].Position != _records[newer].Position)
            {
                return false;
            }

            newer = older;
            older--;
        }

        return true;
    }

    // 100E9C80.
    private void Reset()
    {
        Head = -1;
        Tail = 0;
        Count = 0;
        _lastHead = -1;
        _same = 0;
        _boxDirty = true;
    }

    private (Record A, Record B, float W) Between(float time)
    {
        var index = Find(time);
        var next = index + 1 >= Capacity ? index - (Capacity - 1) : index + 1;
        ref readonly var a = ref _records[index];
        ref readonly var b = ref _records[next];
        return (a, b, (float)((time - (double)a.Time) / ((double)b.Time - a.Time)));
    }

    // 100EAED0: a position into the box, in the newest matrix's axes.
    private void AddToBox(Vector3 position)
    {
        var local = Vector3.Transform(position, _inverse);
        if (_boxDirty)
        {
            _boxMin = _boxMax = local;
            _boxDirty = false;
            return;
        }

        _boxMin = Vector3.Min(_boxMin, local);
        _boxMax = Vector3.Max(_boxMax, local);
    }

    // 100EB040: the box again from all records.
    private void RebuildBox()
    {
        _boxDirty = true;
        var index = Head;
        for (var i = 0; i < Count; i++)
        {
            AddToBox(_records[index].Position);
            index--;
            if (index < 0)
            {
                index += Capacity;
            }
        }
    }

    private static Vector3 Lerp(Vector3 a, Vector3 b, float w) => ((b - a) * w) + a;

    // 1001F2E0: the inverse of a rotation and translation.
    private static Matrix4x4 InverseOrthonormal(in Matrix4x4 m)
    {
        var r = Matrix4x4.Transpose(m with { M41 = 0, M42 = 0, M43 = 0, M14 = 0, M24 = 0, M34 = 0, M44 = 1 });
        var t = m.Translation;
        r.M41 = -((m.M13 * t.Z) + (t.X * m.M11) + (m.M12 * t.Y));
        r.M42 = -((m.M22 * t.Y) + (t.X * m.M21) + (m.M23 * t.Z));
        r.M43 = -((m.M32 * t.Y) + (t.X * m.M31) + (t.Z * m.M33));
        return r;
    }

    /// <summary>
    /// 10020020: the quaternion of a matrix's rotation, with the original's indexing of a row-major
    /// matrix (x, y, z, w).
    /// </summary>
    public static Quaternion ToQuaternion(in Matrix4x4 m)
    {
        Span<float> a = [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34];
        Span<float> q = stackalloc float[4];
        var trace = (double)a[0] + a[5] + a[10];
        if (trace > 0)
        {
            var root = Math.Sqrt(trace + 1);
            q[3] = (float)(0.5 * root);
            var k = 0.5 / root;
            q[0] = (float)((a[(4 * 2) + 1] - a[(4 * 1) + 2]) * k);
            q[1] = (float)((a[(4 * 0) + 2] - a[(4 * 2) + 0]) * k);
            q[2] = (float)((a[(4 * 1) + 0] - a[(4 * 0) + 1]) * k);
            return new Quaternion(q[0], q[1], q[2], q[3]);
        }

        var i = a[5] > a[0] ? 1 : 0;
        if (a[10] > a[5 * i])
        {
            i = 2;
        }

        var j = (i + 1) % 3;
        var kk = (j + 1) % 3;
        var s = Math.Sqrt(a[5 * i] - (a[5 * kk] + a[5 * j]) + 1.0);
        q[i] = (float)(0.5 * s);
        var f = 0.5 / s;
        q[3] = (float)((a[(4 * kk) + j] - a[(4 * j) + kk]) * f);
        q[j] = (float)((a[(4 * j) + i] + a[(4 * i) + j]) * f);
        q[kk] = (float)((a[(4 * kk) + i] + a[(4 * i) + kk]) * f);
        return new Quaternion(q[0], q[1], q[2], q[3]);
    }

    /// <summary>10020220: the rotation matrix of a quaternion, the original's layout.</summary>
    public static Matrix4x4 ToMatrix(Quaternion q)
    {
        var x2 = (double)q.X + q.X;
        var y2 = (double)q.Y + q.Y;
        var z2 = (float)((double)q.Z + q.Z);
        var wx = (float)(x2 * q.W);
        var wy = (float)(y2 * q.W);
        var wz = (float)(z2 * (double)q.W);
        var xx = (float)(x2 * q.X);
        var xy = (float)(y2 * q.X);
        var xz = (float)(z2 * (double)q.X);
        var yy = y2 * q.Y;
        var yz = z2 * (double)q.Y;
        var zz = z2 * (double)q.Z;
        return new Matrix4x4(
            (float)(1 - (zz + yy)), xy - wz, xz + wy, 0,
            xy + wz, (float)(1 - (zz + xx)), (float)(yz - wx), 0,
            xz - wy, (float)(yz + wx), (float)(1 - (yy + xx)), 0,
            0, 0, 0, 1);
    }

    // 10024940: lerp to the nearer of b and −b, then normalise.
    internal static Quaternion Nlerp(Quaternion a, Quaternion b, float w)
    {
        var dot = (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W);
        Quaternion q = dot < 0
            ? new(((b.X + a.X) * w) - a.X, ((b.Y + a.Y) * w) - a.Y, ((b.Z + a.Z) * w) - a.Z, ((a.W + b.W) * w) - a.W)
            : new(((b.X - a.X) * w) + a.X, ((b.Y - a.Y) * w) + a.Y, ((b.Z - a.Z) * w) + a.Z, ((b.W - a.W) * w) + a.W);
        var length = Math.Sqrt((q.W * (double)q.W) + (q.Z * (double)q.Z) + (q.Y * (double)q.Y) + (q.X * (double)q.X));
        if (length != 0)
        {
            var inverse = 1.0 / length;
            q = new((float)(inverse * q.X), (float)(inverse * q.Y), (float)(inverse * q.Z), (float)(inverse * q.W));
        }

        return q;
    }

    /// <summary>A record of the ring (48 bytes from +152).</summary>
    public record struct Record
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public float Time;

        /// <summary>The step's displacement, Δp · step / Δt.</summary>
        public Vector3 Velocity;
        public uint Flag;
    }
}
