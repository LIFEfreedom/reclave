using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>GC:10124E90: десять матриц оружия и состояний сегментов, записанных по тикам атаки.</summary>
public sealed class DoubleTrailHistory : IModelInstance
{
    public const int Capacity = 10;
    private readonly Matrix4x4[] _matrices = new Matrix4x4[Capacity];
    private readonly uint[] _states = new uint[Capacity];
    public int Head { get; private set; } = -1;
    public int Count { get; private set; }
    public int LastTick { get; private set; } = -1;
    public Matrix4x4 Matrix(int age) => _matrices[(Head - age + Capacity) % Capacity];
    public uint State(int age) => _states[(Head - age + Capacity) % Capacity];

    public bool NeedsRefresh(ClientObject? owner, ClientWorld world) =>
        owner is not null && owner.Class.OnMessage(owner, world, new ObjectMessage(0x1041)) != 0;

    public void Refresh(in ModelInstanceRefresh refresh)
    {
        if (refresh.Owner is not null && refresh.Count != 0)
        {
            Push(refresh.Ticks, refresh.Matrix, refresh.Flags);
        }
    }

    public void Push(int tick, in Matrix4x4 matrix, uint state)
    {
        if (tick > LastTick + 3 || tick < LastTick)
        {
            Dispose();
        }

        Head = (Head + 1) % Capacity;
        Count = Math.Min(Count + 1, Capacity);
        _matrices[Head] = matrix;
        _states[Head] = state;
        LastTick = tick;
    }

    public void Dispose()
    {
        Head = -1;
        LastTick = -1;
        Count = 0;
    }
}

/// <summary>Обе кромки ленты клинка, их цвета и координата времени (GC:101729C0).</summary>
public readonly record struct DoubleTrailPoint(Vector3 A, Vector3 B, uint ColorA, uint ColorB, float V);

/// <summary>DoubleTrail, GC:10126A00: след двух точек скелета предмета с четырьмя выборками на тик.</summary>
public sealed class DoubleTrailModel : ProceduralModel
{
    private readonly DoubleTrailPoint[] _points = new DoubleTrailPoint[256];
    public string Surface { get; private set; } = "";
    public int FirstPoint { get; private set; } = 2;
    public int SecondPoint { get; private set; } = 3;

    public override IModelInstance CreateInstance(in ModelInstanceRequest request) => new DoubleTrailHistory();

    public override Box3 Box(in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var count = Points(animation, matrix, _points);
        if (count == 0) return base.Box(animation);
        var inverse = PhysicsWorld.RigidInverse(matrix);
        var min = Vector3.Zero; var max = Vector3.Zero;
        for (var i = 0; i < count; i++)
        {
            var a = Vector3.Transform(_points[i].A, inverse);
            var b = Vector3.Transform(_points[i].B, inverse);
            min = Vector3.Min(min, Vector3.Min(a, b)); max = Vector3.Max(max, Vector3.Max(a, b));
        }
        return new Box3(min, max);
    }

    protected override void OnCreate(string parameters)
    {
        var parts = parameters.Split(',');
        Surface = parts[0].Trim();
        if (parts.Length > 1) FirstPoint = KeyFlags.Number(parts[1]);
        if (parts.Length > 2) SecondPoint = KeyFlags.Number(parts[2]);
        AddSurface(Surface);
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var count = Points(animation, matrix, _points);
        var material = frame.Materials.Surface(Surface);
        frame.Geometry.Begin(material, new DrawPriority(true, material?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        frame.Geometry.DoubleTrail(_points.AsSpan(0, count));
    }

    internal int Points(in ModelAnimation animation, in Matrix4x4 matrix, Span<DoubleTrailPoint> points)
    {
        if (animation.Instance is not DoubleTrailHistory history || history.Count == 0 || animation.Skeleton is null)
        {
            return 0;
        }

        var fraction = (float)((animation.Time0 * 20.0) - history.LastTick - 1.0);
        if (fraction < -1 || fraction > history.Count) return 0;
        Span<Vector3> a = stackalloc Vector3[11];
        Span<Vector3> b = stackalloc Vector3[11];
        if (!AttachPoint(animation.Skeleton, FirstPoint, matrix, out a[0])
            || !AttachPoint(animation.Skeleton, SecondPoint, matrix, out b[0])) return 0;
        for (var i = 0; i < history.Count; i++)
        {
            var m = history.Matrix(i);
            AttachPoint(animation.Skeleton, FirstPoint, m, out a[i + 1]);
            AttachPoint(animation.Skeleton, SecondPoint, m, out b[i + 1]);
        }

        var count = 0;
        for (var i = 0; i < history.Count; i++)
        {
            if (i == 0 && fraction < -0.99989998f) continue;
            var step = i == 0 ? (float)(0.25 / (fraction + 1.0)) : 0.25f;
            var previous = Math.Max(i - 1, 0);
            var next = Math.Min(i + 2, history.Count);
            var color = history.State(i) switch { 1 => 0x60FFFFFFu, 2 => 0xA0FFFFFFu, 3 => uint.MaxValue, _ => 0x00FFFFFFu };
            var age = (float)(i + (double)fraction);
            for (var t = 0f; t < 0.99989998f; t = (float)(t + (double)step))
            {
                var v = (float)((age + (double)t) * 0.1);
                points[count++] = new DoubleTrailPoint(Curve(a[previous], a[i], a[i + 1], a[next], t),
                    Curve(b[previous], b[i], b[i + 1], b[next], t), color, color, v);
                if (v >= 1) break;
            }
        }

        return count;
    }

    /// <summary>GC:10126600 с единичными интервалами; касательные полные, без множителя 0,5.</summary>
    internal static Vector3 Curve(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        static float Component(float a, float b, float c, float d, float t)
        {
            var square = (float)(t * (double)t);
            var cube = (float)(square * (double)t);
            var tangent0 = (float)((float)(c - (double)b) + (double)(float)(b - (double)a));
            var tangent1 = (float)((float)(d - (double)c) + (double)(float)(c - (double)b));
            var coefficient = ((c - (double)b) * 3.0) - (tangent0 + (double)tangent0) - tangent1;
            return (float)(((coefficient + coefficient + tangent0 - tangent1) * -0.33333334f * cube)
                + (tangent0 * (double)t) + (coefficient * square) + b);
        }

        return new Vector3(Component(a.X, b.X, c.X, d.X, t), Component(a.Y, b.Y, c.Y, d.Y, t), Component(a.Z, b.Z, c.Z, d.Z, t));
    }
}
