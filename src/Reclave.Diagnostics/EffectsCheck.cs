using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Client;

namespace Reclave.Diagnostics;

/// <summary>Сообщение класса → локальная искра → модель → удаление через 80 тактов.</summary>
internal sealed class EffectsCheck
{
    private const string StartKey = "CHECK_EFFECT_START";
    private static readonly Vector3 Point = new(1_000_000, 2_000_000, 3_000_000);
    public const int RequiredTicks = 180;
    private readonly ServerWorld _world;
    private readonly int _start;

    public EffectsCheck(ServerWorld world)
    {
        // Registry передаётся по очереди; публикуем расписание до первого сообщения.
        _world = world; _start = world.Tick + 10;
        foreach (var player in world.Players)
        { player?.Registry.Set(ClientRegistry.Main, StartKey, _start); }
    }

    public void Step()
    {
        if (_world.Tick + 1 == _start || _world.Tick + 1 == _start + 90)
        { _world.SendClassMessage(ClientDebris.ClassName, Point, ClientDebris.SparksMessage(Point)); }
    }

    public static bool Active(ClientWorld world) => world.Registry.GetInt(ClientRegistry.Main, StartKey) > 0;

    public static string? Check(ClientWorld world)
    {
        var start = world.Registry.GetInt(ClientRegistry.Main, StartKey);
        if (start <= 0) { return null; }
        var elapsed = world.ServerTick - start;
        var born = elapsed < 90 ? start : start + 90;
        var expected = elapsed is >= 0 and < 80 or >= 90 and < 170 ? 1 : 0;
        var copies = world.ClientObjects.Where(obj => obj.WorldMatrix.Translation == Point).ToArray();
        if (copies.Length != expected) { return $"effects tick {world.ServerTick}: {copies.Length} local sparks, expected {expected}"; }
        foreach (var copy in copies)
        {
            if (copy.Class is not ClientDebrisClient || copy.Core.AnimationTick != born)
            { return $"effects tick {world.ServerTick}: wrong class or birth tick {copy.Core.AnimationTick}, expected {born}"; }
            var resources = world.Resources.Count;
            var sink = new SparkSink(); copy.Class.OnRender(copy, world, sink);
            if (sink.Models != 1 || sink.Point != Point || world.Resources.Count != resources)
            { return $"effects tick {world.ServerTick}: local spark model/position/resource table differs"; }
        }
        return null;
    }

    private sealed class SparkSink : IRenderSink
    {
        public int Models { get; private set; }
        public Vector3 Point { get; private set; }
        public void AddModel(string model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1)
        {
            if (model == "CTM:SurfaceDebris" && animation.ClientData is DebrisTrails) { Models++; Point = matrix.Translation; }
        }
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }
}
