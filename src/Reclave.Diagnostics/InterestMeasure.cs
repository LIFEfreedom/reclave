using System.Globalization;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game.Server;
using Reclave.Game;
using Reclave.Protocol;

namespace Reclave.Diagnostics;

/// <summary>Состав текущего PVS и фактически записанные байты дельт; загрузка мира исключена.</summary>
internal sealed class InterestMeasure(ServerWorld world)
{
    private readonly Dictionary<(int Client, int Index), int> _kinds = [];
    public long Updates { get; private set; }
    public long Objects { get; private set; }
    public long Projectiles { get; private set; }
    public long Explosions { get; private set; }
    public long Effects { get; private set; }
    public long DeltaBytes { get; private set; }
    public long ProjectileExplosionEffectBytes => ProjectileBytes + ExplosionBytes + EffectBytes;
    public long ProjectileExplosionBytes => ProjectileBytes + ExplosionBytes;
    public long ProjectileBytes { get; private set; }
    public long ExplosionBytes { get; private set; }
    public long EffectBytes { get; private set; }
    public long UpdateBytes { get; private set; }

    public void Attach(ServerNetwork network)
    {
        network.RecordWritten += Record;
        network.UpdateMeasured += Update;
    }

    public void Reset()
    {
        Updates = Objects = Projectiles = Explosions = Effects = DeltaBytes = UpdateBytes = 0;
        ProjectileBytes = ExplosionBytes = EffectBytes = 0;
    }

    public void Add(InterestMeasure other)
    {
        Updates += other.Updates; Objects += other.Objects;
        Projectiles += other.Projectiles; Explosions += other.Explosions; Effects += other.Effects;
        DeltaBytes += other.DeltaBytes; UpdateBytes += other.UpdateBytes;
        ProjectileBytes += other.ProjectileBytes; ExplosionBytes += other.ExplosionBytes; EffectBytes += other.EffectBytes;
    }

    public void Record(ClientSession session, ObjectDeltaMeasure record)
    {
        var key = (session.Id, record.Index);
        var kind = record.Deleted ? _kinds.GetValueOrDefault(key)
            : world[record.Index] is { } obj ? Classify(obj) : 0;
        if (record.Deleted) { _kinds.Remove(key); } else { _kinds[key] = kind; }
        if (session.State != SessionState.InGame) { return; }
        DeltaBytes += record.Bytes;
        switch (kind)
        {
            case 1: ProjectileBytes += record.Bytes; break;
            case 2: ExplosionBytes += record.Bytes; break;
            case 3: EffectBytes += record.Bytes; break;
        }
    }

    public void Update(ClientSession session, int bytes)
    {
        if (session.State != SessionState.InGame) { return; }
        Updates++; UpdateBytes += bytes;
        foreach (var obj in world.Objects)
        {
            if (!session.InCurrentSet(obj.Index)) { continue; }
            Objects++;
            switch (Classify(obj))
            {
                case 1: Projectiles++; break;
                case 2: Explosions++; break;
                case 3: Effects++; break;
            }
        }
    }

    internal static int Classify(ServerObject obj) => obj switch
    {
        ProjectileObject => 1,
        ExplosionObject => 2,
        ExtModelObject or WallmarkObject => 3,
        _ when (obj is ModelObject || ModelClasses.Names.Contains(obj.ClassName))
            && (Procedural(obj, obj.Core.Model0) || Procedural(obj, obj.Core.Model1) || Procedural(obj, obj.Core.Model2)) => 3,
        _ => 0,
    };

    private static bool Procedural(ServerObject obj, int model) => model != 0 && obj.World.Resources.NameOf(model).StartsWith("CTM:", StringComparison.Ordinal);

    public string Summary() => string.Create(CultureInfo.InvariantCulture,
        $"interest: updates {Updates}; current objects {Objects}, projectiles {Projectiles}, explosions {Explosions}, effects {Effects}; " +
        $"projectile+explosion+effect objects {(Projectiles + Explosions + Effects) * 100.0 / Math.Max(1, Objects):0.###}%; " +
        $"delta bytes {DeltaBytes}, projectile/explosion/effect bytes {ProjectileBytes}/{ExplosionBytes}/{EffectBytes}; " +
        $"projectile+explosion delta bytes {ProjectileExplosionBytes} ({ProjectileExplosionBytes * 100.0 / Math.Max(1, DeltaBytes):0.###}% of deltas); " +
        $"projectile+explosion+effect delta bytes {ProjectileExplosionEffectBytes} ({ProjectileExplosionEffectBytes * 100.0 / Math.Max(1, DeltaBytes):0.###}% of deltas, " +
        $"{ProjectileExplosionEffectBytes * 100.0 / Math.Max(1, UpdateBytes):0.###}% of Update {UpdateBytes})");
}
