using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

/// <summary>GC:100D9060: локальные искры блока и обломки поверхности на 80 тиков.</summary>
public sealed class ClientDebrisClient : ClientClass
{
    private sealed record Data(int Born, short Seed, Surface? Surface, string[] Models, DebrisTrails Trails);

    public override void OnClassMessage(ClientWorld world, Vector3 point, ReadOnlySpan<byte> data)
    {
        if (ClientDebris.TryReadSparks(data, out point))
        {
            var matrix = Matrix4x4.CreateTranslation(point);
            Spawn(world, matrix, null);
        }
        else if (ClientDebris.TryReadDebris(data, out point, out var normal, out var direction))
        {
            var info = default(CollisionInfo);
            if (!world.Physics.IntersectLine(point + normal, point - normal, CollisionFlags.None, CollisionFlags.World, (MediumFlags)3, 0, true, ref info) || !info.IsHit) return;
            var n = info.Plane.Normal;
            var square = n.LengthSquared();
            if (square <= 0) return;
            var reflected = direction - n * (2 * Vector3.Dot(direction, n) / square);
            var x = EngineAngles.Normalize(reflected);
            if (x == Vector3.Zero) return;
            var y = EngineAngles.Normalize(Vector3.Cross(Vector3.UnitZ, x));
            if (y == Vector3.Zero) y = Vector3.UnitY;
            var z = Vector3.Cross(x, y);
            var matrix = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, point.X + reflected.X, point.Y + reflected.Y, point.Z + reflected.Z, 1);
            Spawn(world, matrix, info.Surface);
        }
    }

    // ReviewV3 №192: seed смешивает такт и позицию — разные вспышки одного такта дают
    // разные обломки; повтор той же вспышки детерминирован. Random остаётся локальным.
    // ReviewV4 D4-3: System.HashCode is seeded randomly per process (NativeAOT included), so the host
    // and the guest - and two --screenshot runs - scattered differently. FNV-1a 32 is deterministic.
    internal static int BurstSeed(int tick, Vector3 at)
    {
        var hash = 2166136261u;
        hash = (hash ^ (uint)tick) * 16777619;
        hash = (hash ^ (uint)(int)MathF.Round(at.X * 64)) * 16777619;
        hash = (hash ^ (uint)(int)MathF.Round(at.Y * 64)) * 16777619;
        hash = (hash ^ (uint)(int)MathF.Round(at.Z * 64)) * 16777619;
        return (int)hash;
    }

    private static void Spawn(ClientWorld world, in Matrix4x4 matrix, Surface? surface)
    {
        // The burst seed mixes the tick and the position: the same burst replays the same debris.
        var random = new Random(BurstSeed(world.RefreshTick, matrix.Translation));
        var models = new string[4];
        for (var i = 0; i < models.Length; i++) models[i] = $"XMD:Effects\\Scatter{random.Next(1, 5)}";
        var seed = (short)random.Next(32768);
        var trails = new DebrisTrails(world.Physics, matrix, random.Next(32768));
        world.CreateClientObject(ClientDebris.ClassName, matrix, new Data(world.RefreshTick, seed, surface, models, trails));
    }

    public override void OnCreateClientObject(ClientObject obj, ClientWorld world, object? data) => obj.ClassData = data;

    /// <summary>#30: its refresh ends its life, so a piece out of view still goes and frees its place.</summary>
    public override bool RefreshesOutOfView => true;

    public override void OnRefresh(ClientObject obj, ClientWorld world)
    {
        if (world.RefreshTick - obj.Core.AnimationTick >= 80) world.DestroyClientObject(obj);
    }

    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.ClassData is not Data data) return;
        var time = (float)((world.ServerTick - data.Born + world.Fraction) * (double)TickTime.Seconds);
        if (time < 0 || time > 4) return;
        var animation = new ModelAnimation { Time0 = time, Anim0 = data.Seed, ClientData = data.Trails };
        sink.AddModel("CTM:SurfaceDebris", obj.WorldMatrix, animation);
        if (data.Surface is null) return;
        for (var i = 0; i < 4; i++)
        {
            data.Trails.Sample(i, time, out var position, out var angles);
            var matrix = EngineAngles.Matrix(angles); matrix.Translation = position;
            sink.AddModel(data.Models[i], matrix * obj.WorldMatrix, animation with { SurfaceOverride = data.Surface });
        }
    }
}
