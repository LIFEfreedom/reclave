namespace Reclave.Audio;

/// <summary>Пружины двойного потока MS100C8250: один шаг каждые 50 мс, независимо от паузы игры.</summary>
public sealed class MusicMixer
{
    private readonly List<MusicPair> _pairs = [];
    private string _atmosphere = "", _battle = "";
    private long _remainderTicks;
    public IReadOnlyList<MusicPair> Pairs => _pairs;
    public MusicPair? Current { get; private set; }

    public bool Matches(string atmosphere, string battle) => _atmosphere.Equals(atmosphere, StringComparison.OrdinalIgnoreCase)
        && _battle.Equals(battle, StringComparison.OrdinalIgnoreCase);

    public MusicPair? Play(string atmosphere, string battle, bool hasAtmosphere, bool hasBattle, bool fade = true)
    {
        if (Matches(atmosphere, battle)) { return null; }
        _atmosphere = atmosphere; _battle = battle;
        var relation = hasAtmosphere && hasBattle ? Current?.Relation ?? 0 : 0;
        var target = hasAtmosphere && hasBattle ? Current?.RelationTarget ?? 0 : 0;
        if (!fade) { _pairs.Clear(); }
        else { foreach (var old in _pairs) { old.Retire(); } }
        Current = new MusicPair(atmosphere, battle, hasAtmosphere, hasBattle, fade ? 0 : 1, relation, target);
        _pairs.Add(Current);
        return Current;
    }

    public void Relation(float value, bool smooth = true)
    {
        if (!float.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
        if (Current is { HasAtmosphere: true, HasBattle: true } pair) { pair.SetRelation(Math.Clamp(value, 0, 1), smooth); }
    }

    public void Stop(bool fade = true)
    {
        if (fade) { Play("", "", false, false); }
        else { _pairs.Clear(); Current = null; _atmosphere = ""; _battle = ""; }
    }

    public void Step()
    {
        foreach (var pair in _pairs) { pair.Step(); }
        _pairs.RemoveAll(pair => pair != Current && pair.Gain < 0.0001f);
    }

    public void Advance(TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(elapsed.Ticks, nameof(elapsed));
        var ticks = checked(_remainderTicks + elapsed.Ticks);
        const long interval = TimeSpan.TicksPerSecond / 20;
        _remainderTicks = ticks % interval;
        for (var steps = ticks / interval; steps > 0; steps--) { Step(); }
    }
}

/// <summary>Затухающие пары сохраняются при быстрой следующей смене (Р15), скорости сбрасываются.</summary>
public sealed class MusicPair
{
    private Spring _gain, _relation;
    public string Atmosphere { get; }
    public string Battle { get; }
    public bool HasAtmosphere { get; }
    public bool HasBattle { get; }
    public float Gain => _gain.Value;
    public float Relation => _relation.Value;
    public float RelationTarget => _relation.Target;
    public float AtmosphereGain => HasAtmosphere ? Math.Max(0, Gain * (1 - Relation)) : 0;
    public float BattleGain => HasBattle ? Math.Max(0, Gain * Relation) : 0;

    internal MusicPair(string atmosphere, string battle, bool hasAtmosphere, bool hasBattle, float gain, float relation, float target)
    {
        Atmosphere = atmosphere; Battle = battle; HasAtmosphere = hasAtmosphere; HasBattle = hasBattle;
        _gain = new Spring { Value = gain, Target = 1 };
        _relation = new Spring { Value = relation, Target = target };
    }

    internal void Retire() { _gain = new Spring { Value = Gain, Target = 0 }; _relation.Velocity = 0; }
    internal void SetRelation(float target, bool smooth)
    {
        _relation.Target = target;
        if (!smooth) { _relation.Value = target; _relation.Velocity = 0; }
    }
    internal void Step() { _gain.Step(); _relation.Step(); }

    private struct Spring
    {
        public float Value, Velocity, Target;
        public void Step() { Velocity = 0.7f * Velocity - 0.0225f * (Value - Target); Value += Velocity; }
    }
}
