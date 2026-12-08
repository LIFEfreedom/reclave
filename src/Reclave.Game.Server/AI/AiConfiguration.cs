using System.Collections.Immutable;
using Reclave.Engine;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server.AI;

[Flags]
public enum AiUseFlags { Shockwave = 1, MagicShield = 2, Summon = 4, Combo = 8, SwitchWeapon = 16, AlwaysBlock = 32, ScriptMute = 64, AlwaysAggressive = 128 }

public enum AiBehaviourKind
{
    Survive = 64, Patrol = 65, Guard = 66, Follow = 67, Explore = 68, Hold = 69,
    Escape = 70, Ambush = 71, Engage = 72, Avoid = 73, Lead = 74,
    Wraith = 75, Zurana = 76, Vatar = 77, Durzu = 78, Dragon = 79,
}

/// <summary>Конфигурация ядра отдельно от состояния такта; повторный Init не стирает ключи.</summary>
public sealed class AiConfiguration
{
    private readonly Dictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, string> Keys => _keys;
    /// <summary>
    /// Is the name given by one of the AI_FRIEND* keys. ReviewV4 #242 (#180): walks the dictionary
    /// itself - Keys.Any with a lambda over the name built a closure and boxed the enumerator.
    /// </summary>
    public bool NamesFriend(string? name)
    {
        foreach (var pair in _keys)
        {
            if (pair.Key.StartsWith("AI_FRIEND", StringComparison.OrdinalIgnoreCase)
                && pair.Value.Equals(name, StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        return false;
    }
    private readonly List<(string Key, string Value, string NamePrefix)> _records = [];
    public IReadOnlyList<(string Key, string Value, string NamePrefix)> Records => _records;

    // Исправление доказанной исходной записи сохраняет её место и контекст префаба.
    internal void CorrectEvent(string key, string original, string corrected)
    {
        for (var i = 0; i < _records.Count; i++)
        {
            var record = _records[i];
            if (record.Key == key && record.Value == original && record.NamePrefix.Length == 0)
            { _records[i] = (key, corrected, record.NamePrefix); }
        }
        // ReviewV3 #179: кэш только из фактически записанного значения — иначе расходится с ключом.
        if (_keys.GetValueOrDefault(key) == original)
        {
            _keys[key] = corrected;
            if (key == "AI_SKILL") { Skill = ParseSkill(corrected); }
            else if (key == "AI_USEFLAGS") { UseFlags = ParseUseFlags(corrected); }
        }
    }
    public string CoreType { get; private set; } = "CHARACTER";
    public AiBehaviourKind Behaviour { get; private set; } = AiBehaviourKind.Survive;
    public float Awareness { get; private set; } = 48;
    public float SightRange { get; private set; } = 1000;
    public float HearingRange { get; private set; } = 500;
    public float FieldOfView { get; private set; } = 0.375f;
    public int Sight { get; private set; } = 50;
    public int Hearing { get; private set; } = 50;
    public int ReactionTicks { get; private set; } = 4;
    public int Rank { get; private set; } = 255;
    // ReviewV2 A6, №147: разбираются один раз при записи ключа, а не при каждом обращении.
    private static readonly ImmutableArray<string> UseFlagNames = ["shockwave", "magicshield", "summon", "combo", "switchweapon", "alwaysblock", "scriptmute", "alwaysaggressive"];
    public int Skill { get; private set; } = 50;
    public int HitRatio => Math.Clamp((int)Number("AI_HITRATIO", 100), 0, 100);
    public float AimBonus => (float)(Number("AI_AIMBONUS", 20) * .05);
    public AiUseFlags UseFlags { get; private set; }

    private static int ParseSkill(string value) => value.Length == 0 ? 50 : Math.Clamp(KeyFlags.Number(value), 0, 100);
    private static AiUseFlags ParseUseFlags(string value) => value.Equals("all", StringComparison.OrdinalIgnoreCase)
        ? (AiUseFlags)255 : (AiUseFlags)KeyFlags.Parse(value, UseFlagNames);
    public float UseRanged { get; private set; } = -1;
    public int ActivationTicks { get; private set; } = 500;
    public bool AlwaysActive { get; private set; }
    public float? DefaultHeading { get; private set; }
    public float ActivationRange { get; private set; } = 1024;
    public float IdleSpeed { get; private set; } = 8;
    public float EvadeSpeed { get; private set; } = 8;
    public float MaxSpeed { get; private set; } = 8;
    public string Leader => _keys.GetValueOrDefault("AI_LEADER") ?? "";
    public string Path => _keys.GetValueOrDefault("AI_PATH") ?? "";
    public string Text(string key) => _keys.GetValueOrDefault(key) ?? "";
    public float Number(string key, float fallback) => _keys.TryGetValue(key, out var value) ? Number(value) : fallback;
    public int Seconds(string key) => _keys.TryGetValue(key, out var value) ? (int)(ObjectPlacement.ParseDouble(value) * 20) : -1;
    public int Immortal => Math.Max(0, KeyFlags.Number(Text("AI_IMMORTAL")));
    public (int Amount, int Period) LifeDrain
    {
        get
        {
            var rate = ObjectPlacement.ParseDouble(Text("AI_LIFEDRAIN")) * .05;
            if (rate == 0) { return (0, 1); }
            return Math.Abs(rate) <= 1 ? (Math.Sign(rate), Math.Max(1, (int)(1 / Math.Abs(rate)))) : ((int)rate, 1);
        }
    }

    /// <summary>Сохраняет и неизвестные ключи особого ядра для последующих частей.</summary>
    public bool Evaluate(string key, string value, string namePrefix = "")
    {
        if (!key.StartsWith("AI_", StringComparison.OrdinalIgnoreCase)) { return false; }
        key = key.ToUpperInvariant();
        _keys[key] = value;
        if (key.StartsWith("AI_EVENT_", StringComparison.Ordinal) || key.StartsWith("AI_IMPULSE", StringComparison.Ordinal))
        { _records.Add((key, value, namePrefix)); }
        if (key == "AI_ONSPAWN_PUSH")
        { _records.Add(("AI_EVENT_ON_SPAWN_PUSH", $"0x111;$this;14;{value}", namePrefix)); }
        switch (key)
        {
            case "AI_TYPE": CoreType = value.ToUpperInvariant(); break;
            case "AI_BEHAVIOUR":
                if (Enum.TryParse<AiBehaviourKind>(value, true, out var behaviour) && Enum.IsDefined(behaviour))
                { Behaviour = behaviour; }
                break;
            case "AI_AWARENESS": Awareness = Number(value); RefreshActivationRange(); break;
            case "AI_SIGHTRANGE": SightRange = Number(value); RefreshActivationRange(); break;
            case "AI_HEARINGRANGE": HearingRange = Number(value); RefreshActivationRange(); break;
            case "AI_FOV": FieldOfView = (float)(ObjectPlacement.ParseDouble(value) * 0.0027777778f); break;
            case "AI_SIGHT": Sight = Math.Clamp(KeyFlags.Number(value), 0, 100); break;
            case "AI_HEARING": Hearing = Math.Clamp(KeyFlags.Number(value), 0, 100); break;
            case "AI_RANK": Rank = Math.Clamp(KeyFlags.Number(value), 0, 255); break;
            case "AI_SKILL": Skill = ParseSkill(value); break;
            case "AI_USEFLAGS": UseFlags = ParseUseFlags(value); break;
            case "AI_REACTION": ReactionTicks = Math.Max(0, (int)(ObjectPlacement.ParseDouble(value) * 40d)); break;
            case "AI_USERANGED": UseRanged = Number(value); break;
            case "AI_ACTIVATIONTIME": ActivationTicks = (int)(ObjectPlacement.ParseDouble(value) * 20); break;
            case "AI_ACTIVATED": AlwaysActive = KeyFlags.Number(value) != 0; break;
            case "AI_DEFAULTHEADING": DefaultHeading = (float)(ObjectPlacement.ParseDouble(value) * 0.0027777778f); break;
            case "AI_ACTIVATIONRANGE": ActivationRange = Number(value); break;
            case "AI_IDLESPEED": IdleSpeed = Number(value); break;
            case "AI_EVADESPEED": EvadeSpeed = Number(value); break;
            case "AI_MAXSPEED": MaxSpeed = Number(value); break;
        }
        return true;
    }

    /// <summary>GC 100AD070: проверка сна читает живые AWARENESS/SIGHTRANGE/HEARINGRANGE,
    /// поэтому runtime-смена (импульс 42 волн выживания) тоже расширяет радиус.</summary>
    private void RefreshActivationRange()
    {
        if (!_keys.ContainsKey("AI_ACTIVATIONRANGE"))
        { ActivationRange = MathF.Max(MathF.Max(Awareness, SightRange), MathF.Max(HearingRange, 1024)); }
    }

    /// <summary>Умолчания вычисляются после ключей и RPG; явно заданные значения сохраняются (Р15).</summary>
    public void Initialize(float characterSpeed)
    {
        RefreshActivationRange();
        if (!_keys.ContainsKey("AI_IDLESPEED")) { IdleSpeed = characterSpeed; }
        if (!_keys.ContainsKey("AI_EVADESPEED")) { EvadeSpeed = characterSpeed; }
        if (!_keys.ContainsKey("AI_MAXSPEED")) { MaxSpeed = characterSpeed; }
    }

    private static float Number(string value) => ObjectPlacement.ParseFloat(value);
}
