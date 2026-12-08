using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Game.Characters;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Server.AI;

[Flags]
public enum AiFact : ushort
{
    Los = 1, Spotted = 2, SpotsUs = 4, Hostile = 8, Attacking = 16,
    Friend = 32, Closing = 64, Detected = 128, Lost = 256,
}

/// <summary>Запись GC:10089E50/1008A0B0, включая один отложенный флаг.</summary>
public sealed class AiKnowledgeEntry(ObjectReference target, AiFact flags = 0, AiFact checkedFacts = 0)
{
    public ObjectReference Target { get; } = target;
    public AiFact Flags { get; private set; } = flags;
    public AiFact Checked { get; private set; } = checkedFacts;
    public AiFact Pending { get; private set; }
    public bool PendingValue { get; private set; }
    public int Period { get; private set; }
    public bool Has(AiFact fact) => (Flags & fact) != 0;
    public bool IsCached(AiFact fact) => (Checked & fact) != 0;
    public void Invalidate(AiFact fact) => Checked &= ~fact;
    public void Set(AiFact fact, bool value)
    { Flags = value ? Flags | fact : Flags & ~fact; Checked |= fact; }
    public void Schedule(AiFact fact, bool value, int period)
    {
        if (period == 0) { Set(fact, value); return; }
        if (Pending == fact && PendingValue == value) { return; }
        if (Pending != 0) { Set(Pending, PendingValue); }
        Pending = fact; PendingValue = value; Period = period;
    }
    public void Tick(int tick)
    {
        if (Pending != 0 && tick % Period == 0)
        { Set(Pending, PendingValue); Pending = 0; PendingValue = false; Period = 0; }
        ClearAt(AiFact.Los, Has(AiFact.Los) ? 1 : 10, tick);
        ClearAt(AiFact.Spotted, Has(AiFact.Spotted) ? 100 : 1, tick);
        ClearAt(AiFact.SpotsUs, Has(AiFact.SpotsUs) ? 100 : 1, tick);
        ClearAt(AiFact.Attacking, Has(AiFact.Attacking) ? 10 : 1, tick);
        if (!Has(AiFact.Hostile)) { Checked &= ~AiFact.Hostile; }
        ClearAt(AiFact.Closing, 5, tick);
        // Р15: память DETECTED зависит от собственного бита, а не ATTACKING.
        ClearAt(AiFact.Detected, Has(AiFact.Detected) ? 100 : 1, tick);
    }
    private void ClearAt(AiFact flag, int period, int tick)
    { if (tick % period == 0) { Checked &= ~flag; } }
    public bool Query(AiFact fact, Func<bool> evaluate)
    { if ((Checked & fact) == 0) { Set(fact, evaluate()); } return Has(fact); }
    // ReviewV4 #242 (#180): the queries the AI tick runs take a caller state and static
    // delegates - an unsettled fact is recomputed every tick of a fight, and a closure per
    // query cost bytes per tick per entry. The Func overloads are the same queries for tests.
    public bool Query<TState>(AiFact fact, TState state, Func<TState, bool> evaluate)
    { if ((Checked & fact) == 0) { Set(fact, evaluate(state)); } return Has(fact); }
    public bool Detected(Func<bool> evaluate) => Query(AiFact.Detected, () => Has(AiFact.Spotted | AiFact.Lost) || evaluate());
    public bool SpotsUs(Func<bool> detected, Func<bool> observes, Func<bool>? hostile = null)
        => SpotsUs((Detected: detected, Observes: observes, Hostile: hostile), static s => s.Detected(), static s => s.Observes(),
            hostile is null ? null : static s => s.Hostile!());
    public bool SpotsUs<TState>(TState state, Func<TState, bool> detected, Func<TState, bool> observes, Func<TState, bool>? hostile = null)
    {
        if ((Checked & AiFact.SpotsUs) == 0)
        {
            Set(AiFact.SpotsUs, detected(state)
                && (Has(AiFact.SpotsUs) || (hostile is null ? Has(AiFact.Hostile) : hostile(state)) || observes(state)));
        }
        return Has(AiFact.SpotsUs);
    }
    public bool Spotted(Func<bool> detected, Func<bool> aware, Func<bool> sight, bool stealth, int reaction, Action alert)
        => Spotted((Detected: detected, Aware: aware, Sight: sight, Alert: alert), static s => s.Detected(), static s => s.Aware(),
            static s => s.Sight(), stealth, reaction, static s => s.Alert());
    public bool Spotted<TState>(TState state, Func<TState, bool> detected, Func<TState, bool> aware, Func<TState, bool> sight,
        bool stealth, int reaction, Action<TState> alert)
    {
        if ((Checked & AiFact.Spotted) != 0) { return Has(AiFact.Spotted); }
        bool spotted;
        if (Has(AiFact.Spotted))
        {
            spotted = !stealth;
            if (stealth) { Set(AiFact.Lost, true); }
        }
        else
        {
            if (detected(state) && (aware(state) || sight(state))) { Schedule(AiFact.Spotted, true, reaction); alert(state); }
            spotted = Has(AiFact.Spotted);
        }
        Set(AiFact.Spotted, spotted);
        return Has(AiFact.Spotted);
    }
}

/// <summary>Восприятие и память одного персонажа; ссылки проверяются до чтения каждого факта.</summary>
public sealed class AiKnowledge(AiCore core)
{
    private readonly Dictionary<ObjectReference, AiKnowledgeEntry> _entries = [];
    public IReadOnlyCollection<AiKnowledgeEntry> Entries => _entries.Values;
    private CharacterObject Owner => core.Owner;
    private ServerWorld World => Owner.World;
    public AiKnowledgeEntry Entry(CharacterObject target)
    {
        var reference = World.Reference(target.Index);
        if (!_entries.TryGetValue(reference, out var entry)) { _entries.Add(reference, entry = new(reference)); }
        return entry;
    }
    // ReviewV3 #180: снимок записей в готовый буфер без аллокаций (вместо Entries.ToArray()).
    internal int CopyEntries(AiKnowledgeEntry[] destination)
    {
        _entries.Values.CopyTo(destination, 0);
        return _entries.Count;
    }
    // ReviewV4 #242 (#180): is the fact set and settled in any entry - over the dictionary's own
    // struct enumerator, without boxing it as Entries.Any did.
    internal bool AnyConfirmed(AiFact fact)
    {
        foreach (var entry in _entries.Values) { if (entry.Has(fact) && entry.IsCached(fact)) { return true; } }
        return false;
    }
    // ReviewV3 #176: прямой O(1)-поиск записи без создания (для линейной очистки множеств целей).
    internal AiKnowledgeEntry? Find(ObjectReference reference)
        => _entries.TryGetValue(reference, out var entry) ? entry : null;
    private readonly Dictionary<ObjectReference, int> _relations = [];
    public void SetRelation(CharacterObject target, int relation)
    {
        var reference = World.Reference(target.Index); _relations[reference] = relation;
        var entry = Entry(target); entry.Set(AiFact.Friend, relation > 0); entry.Set(AiFact.Hostile, relation < 0);
    }
    internal void WriteRelations(BinaryWriter writer)
    {
        writer.Write(_relations.Count);
        foreach (var pair in _relations.OrderBy(p => p.Key.Index))
        { writer.Write(pair.Key.Index); writer.Write(pair.Key.Generation); writer.Write(pair.Value); }
    }
    public void Clear() { _entries.Clear(); _relations.Clear(); }
    public void Tick(int tick)
    {
        // ReviewV3 #180: без копий — структурные перечислители, удаления через stackalloc.
        if (_relations.Count > 0)
        {
            Span<ObjectReference> stale = stackalloc ObjectReference[_relations.Count];
            var staleCount = 0;
            foreach (var reference in _relations.Keys)
            { if (World.Resolve(reference) < 0) { stale[staleCount++] = reference; } }
            for (var i = 0; i < staleCount; i++) { _relations.Remove(stale[i]); }
        }
        if (_entries.Count > 0)
        {
            Span<ObjectReference> stale = stackalloc ObjectReference[_entries.Count];
            var staleCount = 0;
            foreach (var pair in _entries)
            {
                if (World.Resolve(pair.Key) < 0 || World[pair.Key.Index] is not CharacterObject c || !AiWorld.Valid(c))
                { stale[staleCount++] = pair.Key; continue; }
                pair.Value.Tick(tick);
            }
            for (var i = 0; i < staleCount; i++) { _entries.Remove(stale[i]); }
        }
    }
    public static bool Enemy(int ownTeam, int targetTeam) => ownTeam switch
    {
        >= 0 => targetTeam != ownTeam && targetTeam != -2,
        -1 => targetTeam != -1, -2 => false, -3 => targetTeam is not (-2 or -3), -4 => true, _ => false,
    };
    public static bool Ally(int ownTeam, int targetTeam) => ownTeam switch
    { >= 0 => ownTeam == targetTeam, -1 => targetTeam == -1, -2 or -3 => targetTeam is -2 or -3, _ => false };
    public bool Friend(CharacterObject target)
    {
        if (target == Owner || !AiWorld.Valid(target)) { return false; }
        if (SameSide(target)) { return true; }
        if (_relations.TryGetValue(World.Reference(target.Index), out var relation)) { return relation > 0; }
        var friend = Ally(Owner.Team, target.Team) || Owner.Ai.NamesFriend(target.Name);
        // GC:100B2850/100A8FF0: отрицательный запрос не создаёт запись и не помечает FRIEND проверенным.
        if (friend && _entries.TryGetValue(World.Reference(target.Index), out var entry)) { entry.Set(AiFact.Friend, true); }
        return friend;
    }
    /// <summary>GC:100B2850 by knowledge index: no entry is no friend.</summary>
    internal bool KnownFriend(CharacterObject target)
        => _entries.ContainsKey(World.Reference(target.Index)) && Friend(target);
    // ReviewV9 G9-1: a companion and its summoner are one side, and the match's team-mates of that
    // side are its allies (in the modes every player is team −4, which alone says "enemy of all").
    private bool SameSide(CharacterObject target) =>
        Owner.Camp == target.Camp
        || (Owner.Camp != Owner && World[ServerWorld.GameObjectIndex] is GameObject game && game.MatchAllies(Owner, target));

    public bool Enemy(CharacterObject target)
    {
        if (target == Owner || !AiWorld.Valid(target)) { return false; }
        if (SameSide(target)) { return false; }
        var reference = World.Reference(target.Index);
        if (_relations.TryGetValue(reference, out var relation)) { return relation < 0; }
        // GC:100A2C40: проверка команды не запрашивает и не создаёт факт FRIEND.
        // #143: союзник по команде — не враг и по факту HOSTILE (без явного отрицательного отношения).
        if (Ally(Owner.Team, target.Team)) { return false; }
        // ReviewV4 #237: for a civilian owner (-2) 100A2C40 is always false, so an
        // alert's HOSTILE mark alone never makes an enemy there - only the explicit
        // negative relation above does (the #227 model).
        return Enemy(Owner.Team, target.Team)
            || (Owner.Team != -2 && _entries.TryGetValue(reference, out var entry) && entry.Has(AiFact.Hostile));
    }
    internal bool ShouldRemember(CharacterObject target) => target != Owner && AiWorld.Valid(target)
        && (Enemy(target) || target.PlayerNumber >= 0
            || _relations.GetValueOrDefault(World.Reference(target.Index)) > 0
            || Owner.Ai.NamesFriend(target.Name));
    public Vector3 Position(CharacterObject target) => World.WorldMatrix(target.Index).Translation;
    public Vector3 Eye(CharacterObject target) => Position(target)
        + ((target.Core.Flags & CharacterFlags.Crouching) != 0 ? target.State.CameraCrouchHead : target.State.CameraStandHead);
    public bool Los(CharacterObject target)
    {
        // ReviewV4 #242 (#180): the fact queries below pass (knowledge, target) to static
        // delegates - no closure per query, settled or not (see AiKnowledgeEntry.Query).
        return Entry(target).Query(AiFact.Los, (Knowledge: this, Target: target), static s => s.Knowledge.Trace(s.Target));
    }
    /// <summary>GC:100A8380: the bare trace, without a knowledge entry or a cached LOS fact.</summary>
    internal bool Trace(CharacterObject target)
    {
        var bounds = World.Physics.Bounds(target.Index);
        var body = Position(target);
        var height = (float)(((double)bounds.Max.Z - bounds.Min.Z) * .6f + bounds.Min.Z - body.Z);
        body.Z += height;
        var point = AiPerception.TracePoints([body, Eye(target) - Vector3.UnitZ * 4], target.Index, this,
            static (knowledge, point) => knowledge.TraceFromEye(point));
        return point != new Vector3(float.MaxValue);
    }
    private (bool Hit, int Object) TraceFromEye(Vector3 point)
    {
        var info = CollisionInfo.Create() with { TraceMode = 1 };
        var hit = World.Physics.IntersectLine(Owner.Ai.CoreType == "WRAITH" ? Position(Owner) : Eye(Owner), point, 0, (CollisionFlags)0x24,
            (MediumFlags)3, Owner.Index, true, ref info);
        return (hit && info.IsHit, info.Object);
    }
    public static double Visibility(float ownMotionSquared, float targetMotionSquared, bool waiting, bool stealth)
    {
        var target = targetMotionSquared < 1 ? 1f : targetMotionSquared < 16 ? 1.25f : 2f;
        var own = ownMotionSquared < 1 ? 1f : ownMotionSquared < 16 ? .75f : .5f;
        var value = target * own;
        if (waiting) { value *= 1.5f; }
        return stealth ? (double)value * 0.1f : value;
    }
    public static float Noise(float motionSquared, bool waiting, bool crouching)
        => waiting ? 15 : crouching ? 0 : motionSquared < 1 ? 0 : motionSquared < 16 ? 2 : motionSquared < 36 ? 5 : 10;
    private float MotionSquared(CharacterObject c) => AiWorld.Of(World).Motion(c).LengthSquared();
    public bool Awareness(CharacterObject target) => Owner.Ai.CoreType == "WRAITH"
        ? AiWraithRules.Awareness(Position(Owner), Position(target), AiWorld.Of(World).Motion(target), Owner.Ai.Awareness,
            target.Rpg.Attribute("wait").Current != 0)
        : AiPerception.Awareness(Position(Owner), Position(target), Owner.Ai.Awareness);
    public bool Sight(CharacterObject target, bool alerted)
    {
        if (Owner.Ai.CoreType == "WRAITH") { return false; }
        var visible = Visibility(MotionSquared(Owner), MotionSquared(target), target.Rpg.Attribute("wait").Current != 0, target.AiStealth);
        // ReviewV4 #242 (#180): static lambdas over a (knowledge, target) state - no closure per call.
        return AiPerception.Sight(Position(Owner), Position(target), Eye(Owner), Owner.Motion.Look.Z, Owner.Ai.SightRange,
            Owner.Ai.Sight, Owner.Ai.FieldOfView, alerted, visible, (Knowledge: this, Target: target),
            static s => s.Knowledge.World.RandomFraction("AiKnowledge.Sight.1", s.Knowledge.Owner.Index),
            static s => s.Knowledge.Los(s.Target));
    }
    public bool Hearing(CharacterObject target)
    {
        if (Owner.Ai.CoreType == "WRAITH") { return false; }
        return AiPerception.Hearing(core.Tick, Owner.Ai.Hearing, Owner.Ai.HearingRange, Position(Owner), Position(target),
            MotionSquared(Owner), MotionSquared(target), target.Rpg.Attribute("wait").Current != 0,
            (target.Core.Flags & CharacterFlags.Crouching) != 0 || CharacterStep.AnimationStateOf(Owner.Core) == 2,
            (Knowledge: this, Target: target), static s => s.Knowledge.HearingWall(s.Target),
            static s => s.Knowledge.World.RandomFraction("AiKnowledge.Hearing.1", s.Knowledge.Owner.Index));
    }
    private bool HearingWall(CharacterObject target)
    {
        // GC:100A2880: отдельная трасса WORLD от тела к телу, без кэша зрительного LOS.
        var info = CollisionInfo.Create();
        return World.Physics.IntersectLine(Position(Owner), Position(target), 0, (CollisionFlags)1,
            (MediumFlags)3, 0, true, ref info);
    }
    public bool Attacking(CharacterObject target)
    {
        var e = Entry(target);
        // GC:100A8B40 проверяет сторону один раз, через 100A2D10 → 100A2C40, и только по
        // команде: отношения сценария и FRIEND там не читаются. Не-враг по команде (союзник,
        // нейтрал, любая цель владельца −2) сразу даёт ложь — без геометрии и без HOSTILE
        // (ReviewV3 #177).
        // Отличие ремейка одно (Р15 5.5; #227, A4-1): явное отрицательное отношение пропускает
        // и не-врага по команде, в том числе у владельца −2 — объявленный врагом атакует как
        // враг, как его и выбирает Enemy(). Явное неотрицательное отношение к врагу по команде
        // ворота не закрывает, как и в оригинале (ReviewV5 #261 A5-5, ReviewV6 #284 A6-3).
        if (!Enemy(Owner.Team, target.Team)
            && (!_relations.TryGetValue(World.Reference(target.Index), out var relation) || relation >= 0))
        { return e.Query(AiFact.Attacking, static () => false); }
        return e.Query(AiFact.Attacking, (Knowledge: this, Target: target, Entry: e),
            static s => s.Knowledge.AttackingNow(s.Entry, s.Target));
    }
    private bool AttackingNow(AiKnowledgeEntry e, CharacterObject target)
    {
        var result = target.AiAttackActive && AiPerception.Attacking(true, Detected(target),
            target.AiMeleeAttack, Position(Owner), Position(target), target.Motion.Look.Z, (Knowledge: this, Target: target),
            static s => s.Knowledge.Los(s.Target));
        if (result) { e.Schedule(AiFact.Hostile, true, 0); }
        return result;
    }
    public bool Spotted(CharacterObject target)
    {
        // GC:10085C60: Wraith отмечает цель сразу, без задержки реакции наземного ядра.
        var entry = Entry(target);
        if (entry.IsCached(AiFact.Spotted)) { return entry.Has(AiFact.Spotted); }
        var state = (Knowledge: this, Target: target);
        if (Owner.Ai.CoreType == "WRAITH")
        { return entry.Query(AiFact.Spotted, state, static s => s.Knowledge.Awareness(s.Target) || s.Knowledge.Attacking(s.Target)); }
        return entry.Spotted(state, static s => s.Knowledge.Detected(s.Target), static s => s.Knowledge.Awareness(s.Target),
            static s => s.Knowledge.Sight(s.Target, false), target.AiStealth, Owner.Ai.ReactionTicks,
            static s => s.Knowledge.PerceptionAlert(s.Target));
    }
    private void PerceptionAlert(CharacterObject target) => core.PerceptionAlert(target);
    public bool Detected(CharacterObject target)
    {
        var entry = Entry(target);
        return entry.Query(AiFact.Detected, (Knowledge: this, Target: target, Entry: entry),
            static s => s.Knowledge.DetectedNow(s.Entry, s.Target));
    }
    private bool DetectedNow(AiKnowledgeEntry entry, CharacterObject target)
    {
        var detected = entry.Has(AiFact.Spotted | AiFact.Lost) || Awareness(target) || Hearing(target) || Sight(target, true);
        // GC:100A86D0: шум создаётся внутри ленивого запроса, в том числе из события сценария.
        if (detected) { core.DetectedNoise(target); }
        return detected;
    }
    public bool SpotsUs(CharacterObject target)
    {
        var entry = Entry(target);
        return entry.SpotsUs((Knowledge: this, Target: target, Entry: entry), static s => s.Knowledge.Detected(s.Target),
            static s => s.Knowledge.Observes(s.Target),
            static s => s.Entry.Query(AiFact.Hostile, (s.Knowledge, s.Target), static h => h.Knowledge.Attacking(h.Target)));
    }
    private bool Observes(CharacterObject target) => target.UsesClientControlFrames
        ? AiPerception.DistanceSquared(Position(Owner), Position(target)) < 10000
            || Math.Abs(AiPerception.Angle(Position(target), Position(Owner), target.Motion.Look.Z)) < .15000001 && Los(target)
        : target.Brain.Knowledge._entries.ContainsKey(World.Reference(Owner.Index)) && target.Brain.Knowledge.Spotted(Owner);
    public bool Closing(CharacterObject target)
        => Entry(target).Query(AiFact.Closing, (Knowledge: this, Target: target), static s => s.Knowledge.Approaches(s.Target));
    private bool Approaches(CharacterObject target)
    {
        var here = Position(Owner); var there = Position(target);
        var distance = Vector3.DistanceSquared(here, there);
        if (distance >= 40000) { return false; }
        var service = AiWorld.Of(World);
        var next = here + service.Motion(Owner) - service.Motion(target);
        var future = Vector3.DistanceSquared(next, there);
        return future <= distance && future < 2304;
    }
    public void RelationsChanged()
    { foreach (var e in _entries.Values) { e.Invalidate(AiFact.Friend); } }
}
