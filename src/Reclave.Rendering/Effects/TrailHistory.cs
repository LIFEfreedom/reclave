using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;

namespace Reclave.Rendering;

/// <summary>История SpeedTrail (GC:100E9000): 20 записей, перемещение за отрезок и время носителя.</summary>
public sealed class TrailHistory(float step) : IModelInstance
{
    public const int Capacity = 20;
    private readonly Record[] _records = new Record[Capacity];
    public float Step { get; } = step;
    public int Head { get; private set; } = -1;
    public int Count { get; private set; }
    public int Tail => Count == 0 ? 0 : (Head - Count + 1 + Capacity) % Capacity;
    public ref readonly Record this[int index] => ref _records[index];

    public void Refresh(in ModelInstanceRefresh refresh)
    {
        if (refresh.Owner is not null && refresh.Count != 0)
        {
            Push(refresh.Matrix, (float)(refresh.Ticks * (double)0.05f), refresh.Flags);
        }
    }

    /// <summary>Запись GC:100E9000; голова уточняется и на тике, и на кадре.</summary>
    public void Push(in Matrix4x4 matrix, float time, uint flag, bool insertStart = true)
    {
        if ((Count > 1 && (_records[Tail].Time > time || _records[Tail].Time > _records[Head].Time))
            || (Count > 0 && _records[Head].Time - 0.2 > time))
        {
            Dispose();
        }

        if (Count == 0 && time > 0 && insertStart)
        {
            Push(matrix, 0, flag, false);
        }

        var previous = (Head - 1 + Capacity) % Capacity;
        var distance = 0f;
        if (Count < 2)
        {
            Head = (Head + 1) % Capacity;
            Count++;
        }
        else
        {
            if (time - (double)_records[previous].Time > Step)
            {
                Head = (Head + 1) % Capacity;
                Count = Math.Min(Count + 1, Capacity);
            }

            var d = matrix.Translation - _records[previous].Position;
            distance = (float)Math.Sqrt((d.X * (double)d.X) + (d.Y * (double)d.Y) + (d.Z * (double)d.Z));
        }

        _records[Head] = new Record(matrix.Translation, ParticleHistory.ToQuaternion(matrix), time, distance, flag);
    }

    /// <summary>GC:100E93D0, режим 0. За пределами истории выборка отсутствует.</summary>
    public bool TrySample(float time, out Matrix4x4 matrix, out float distance, out uint flag)
    {
        matrix = Matrix4x4.Identity;
        distance = 0;
        flag = 0;
        if (Count == 0 || time < _records[Tail].Time || time > _records[Head].Time)
        {
            return false;
        }

        var index = Head;
        if (time != _records[Head].Time)
        {
            for (var i = 1; i < Count; i++)
            {
                index = (index - 1 + Capacity) % Capacity;
                if (_records[index].Time <= time)
                {
                    break;
                }
            }
        }

        ref readonly var a = ref _records[index];
        var position = a.Position;
        var rotation = a.Rotation;
        distance = a.Distance;
        flag = a.Flag;
        if (time != a.Time)
        {
            ref readonly var b = ref _records[(index + 1) % Capacity];
            var w = (float)((time - (double)a.Time) / (b.Time - (double)a.Time));
            position = ((b.Position - a.Position) * w) + a.Position;
            rotation = ParticleHistory.Nlerp(a.Rotation, b.Rotation, w);
            distance = (float)(((b.Distance - (double)a.Distance) * w) + a.Distance);
        }

        matrix = ParticleHistory.ToMatrix(rotation);
        matrix.Translation = position;
        return true;
    }

    /// <summary>Все позиции истории в координатах текущего кадра; ширина добавляется моделью.</summary>
    public Box3 Box(in Matrix4x4 matrix, float width)
    {
        var inverse = PhysicsWorld.RigidInverse(matrix);
        var min = Vector3.Zero;
        var max = Vector3.Zero;
        for (var i = 0; i < Count; i++)
        {
            var point = Vector3.Transform(_records[(Head - i + Capacity) % Capacity].Position, inverse);
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
        }

        var r = new Vector3(Math.Abs(width));
        return new Box3(min - r, max + r);
    }

    public void Dispose()
    {
        Head = -1;
        Count = 0;
    }

    public readonly record struct Record(Vector3 Position, Quaternion Rotation, float Time, float Distance, uint Flag);
}
