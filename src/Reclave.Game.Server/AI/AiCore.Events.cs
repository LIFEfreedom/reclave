using System.Collections.Immutable;
using Reclave.Engine;
using Reclave.Engine.Server;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private static readonly ImmutableArray<string> EventNames = ["ON_SPAWN", "ON_DIE", "ON_INJURED", "ON_UNDER_ATTACK",
        "ON_SPOTTED_BY_ENEMY", "ON_ENEMY_DETECTED", "ON_ENEMY_SPOTTED", "ON_IN_MELEE", "ON_AREA_SECURE",
        "ON_IDLE", "ON_MEET_PLAYER", "ON_MEET_PLAYER_AGAIN", "ON_BADLY_INJURED", "ON_IN_DANGER", "ON_IS_SAFE"];
    private readonly Dictionary<string, int> _eventTicks = new(StringComparer.Ordinal);
    private readonly HashSet<ObjectReference> _detectedEvents = [], _spottedEvents = [];
    // ReviewV3 #180: переиспользуемый снимок записей знания (только проход событий; без общих буферов
    // из-за синхронных Send, вкладывающих Alert в тот же такт). Пустой массив — ленивый рост по факту.
    private AiKnowledgeEntry[] _eventsSnapshot = [];
    private int _lifeEpoch;
    internal int Lifetime => _lifeEpoch;
    private bool _diedEvent;
    private bool Continuation(int world, int life, bool allowDead = false, bool allowDestroyed = false) => World.WorldNumber == world
        && _lifeEpoch == life && ReferenceEquals(World[Owner.Index], Owner) && (allowDestroyed || !Owner.IsDestroyed) && (allowDead || !Owner.IsDead);
    private void ResetEvents()
    { _lifeEpoch++; _diedEvent = false; _eventTicks.Clear(); _detectedEvents.Clear(); _spottedEvents.Clear(); }
    private bool Event(string name, ObjectReference activator = default, bool allowDead = false)
    {
        var world = World.WorldNumber; var life = _lifeEpoch; var destroyed = Owner.IsDestroyed;
        if (_eventTicks.GetValueOrDefault(name, -1) == World.Tick) { return Continuation(world, life, allowDead, destroyed); }
        // До рассылки: событие может синхронно вызвать новое событие или уничтожить владельца.
        _eventTicks[name] = World.Tick;
        var source = activator.Index > 0 && World.Resolve(activator) >= 0 ? activator.Index : -1;
        // ReviewV3 #180: перебор записей по индексу без LINQ и без массива.
        var records = Config.Records;
        for (var i = 0; i < records.Count; i++)
        {
            var key = records[i];
            if (!key.Key.StartsWith("AI_EVENT_", StringComparison.OrdinalIgnoreCase)) { continue; }
            // ReviewV4 A4-3: no substring - the range slice allocated a string per record per call.
            var suffix = key.Key.AsSpan(9);
            string? kind = null;
            for (var n = 0; n < EventNames.Length; n++)
            { if (suffix.StartsWith(EventNames[n], StringComparison.OrdinalIgnoreCase)) { kind = EventNames[n]; break; } }
            if (kind != name) { continue; }
            EventMessage(i, key.Value, key.NamePrefix).Send(World, Owner.Index, source);
            if (!Continuation(world, life, allowDead, destroyed)) { return false; }
        }
        return Continuation(world, life, allowDead, destroyed);
    }
    // ReviewV4 #242 (#180): ON_IN_MELEE fires every tick of a melee, and parsing its record
    // allocated the message and its strings each time. The parsed record is immutable, so it is
    // kept per record slot and parsed again only when that slot's text or name prefix changed.
    private (string Value, string NamePrefix, SimpleMessage? Message)[] _eventMessages = [];
    private SimpleMessage EventMessage(int record, string value, string namePrefix)
    {
        if (_eventMessages.Length <= record) { Array.Resize(ref _eventMessages, Math.Max(record + 1, Config.Records.Count)); }
        ref var cached = ref _eventMessages[record];
        if (cached.Message is null || !string.Equals(cached.Value, value, StringComparison.Ordinal)
            || !string.Equals(cached.NamePrefix, namePrefix, StringComparison.Ordinal))
        { cached = (value, namePrefix, SimpleMessage.Parse(value, namePrefix)); }
        return cached.Message;
    }
    private bool Startup()
    {
        var world = World.WorldNumber; var life = _lifeEpoch;
        // ReviewV3 #180: см. Event — перебор по индексу без LINQ.
        var impulses = Config.Records;
        for (var i = 0; i < impulses.Count; i++)
        {
            var key = impulses[i];
            if (!key.Key.StartsWith("AI_IMPULSE", StringComparison.OrdinalIgnoreCase)) { continue; }
            var separator = key.Value.IndexOf(';', StringComparison.Ordinal);
            var code = KeyFlags.Number(separator < 0 ? key.Value : key.Value[..separator]);
            DispatchImpulse(new ObjectMessage(GameMessages.AiImpulse, code, -1, Owner.Index,
                Data: separator < 0 ? null : key.Value[(separator + 1)..]));
            if (!Continuation(world, life)) { return false; }
        }
        if (Config.Number("AI_ONSTART_PAUSE", 0) != 0) { PauseScript(); }
        if (Config.Number("AI_ONSTART_AGGRESSIVE", 0) != 0) { AggressiveScript(ObjectReference.None); }
        return Event("ON_SPAWN");
    }
    private bool PerceptionEvents()
    {
        // ReviewV3 #180: один проход по записям вместо трёх Any.
        var checkSpotted = Config.Number("AI_ONENEMYSPOTTED_RELEASE", 0) != 0;
        var checkDetected = false; var checkMelee = false;
        var eventRecords = Config.Records;
        for (var r = 0; r < eventRecords.Count && (!checkSpotted || !checkDetected || !checkMelee); r++)
        {
            var recordKey = eventRecords[r].Key;
            if (!checkSpotted && recordKey.StartsWith("AI_EVENT_ON_ENEMY_SPOTTED", StringComparison.OrdinalIgnoreCase)) { checkSpotted = true; }
            else if (!checkDetected && recordKey.StartsWith("AI_EVENT_ON_ENEMY_DETECTED", StringComparison.OrdinalIgnoreCase)) { checkDetected = true; }
            else if (!checkMelee && recordKey.StartsWith("AI_EVENT_ON_IN_MELEE", StringComparison.OrdinalIgnoreCase)) { checkMelee = true; }
        }
        // ReviewV2 A6, №147: без множеств на такт; биты seen фиксируют членство в момент визита
        // для событий этого прохода. PurgeStale ниже биты не смотрит: она читает живой
        // флаг записи в момент очистки, как пересечение в конце оригинала.
        var anySpotted = false;
        var liveCount = Knowledge.Entries.Count;
        if (_eventsSnapshot.Length < liveCount) { _eventsSnapshot = new AiKnowledgeEntry[liveCount]; }
        var entryCount = Knowledge.CopyEntries(_eventsSnapshot);
        var entries = _eventsSnapshot;
        Span<byte> seen = stackalloc byte[entryCount];
        for (var i = 0; i < entryCount; i++)
        {
            var entry = entries[i];
            var target = Resolve(entry.Target);
            if (target is null || !Knowledge.Enemy(target)) { continue; }
            // GC:1008DD00 проверяет условие только у событий с зарегистрированными сообщениями.
            if (checkDetected) { Knowledge.Detected(target); }
            if (checkSpotted) { Knowledge.Spotted(target); }
            if (checkMelee) { Knowledge.Attacking(target); }
            if (entry.Has(AiFact.Detected))
            {
                seen[i] |= 1;
                if (_detectedEvents.Add(entry.Target) && !Event("ON_ENEMY_DETECTED", entry.Target)) { return false; }
            }
            if (entry.Has(AiFact.Spotted))
            {
                seen[i] |= 2;
                anySpotted = true;
                if (_spottedEvents.Add(entry.Target))
                {
                    if (!Event("ON_ENEMY_SPOTTED", entry.Target)) { return false; }
                    SeenVoice(target);
                    if (Config.Number("AI_ONENEMYSPOTTED_RELEASE", 0) != 0)
                    { World.Send(Owner.Index, new ObjectMessage(GameMessages.AiImpulse, 0, target.Index, Sender: Owner.Index)); }
                }
            }
            // ReviewV4 A4-3: Event() scans every record - skip it when no ON_IN_MELEE handler is
            // configured (checkMelee pre-scan above), instead of scanning for nothing every tick.
            if (checkMelee && entry.Has(AiFact.Attacking) && AiPerception.DistanceSquared(Position, Knowledge.Position(target)) < 10000
                && !Event("ON_IN_MELEE", entry.Target)) { return false; }
        }
        if (_spottedEvents.Count > 0 && !anySpotted)
        {
            if (!Event("ON_AREA_SECURE")) { return false; }
            _seenVoice = _seenFarVoice = _battleVoice = _noiseVoice = false;
        }
        for (var i = 0; i < entryCount; i++)
        {
            if ((seen[i] & 1) == 0) { _detectedEvents.Remove(entries[i].Target); }
            if ((seen[i] & 2) == 0) { _spottedEvents.Remove(entries[i].Target); }
        }
        // IntersectWith in the original also drops members with no live entry
        // (destroyed targets); collect them below without any allocation.
        PurgeStale(_detectedEvents, AiFact.Detected);
        PurgeStale(_spottedEvents, AiFact.Spotted);
        return true;
    }
    // ReviewV3 #176: было O(поле x записи); прямой O(1)-поиск записи в словаре знания,
    // итого O(поле). Флаг читается вживую — те же объекты, что в снимке entries выше.
    private void PurgeStale(HashSet<ObjectReference> field, AiFact fact)
    {
        Span<ObjectReference> stale = stackalloc ObjectReference[field.Count];
        var count = 0;
        foreach (var member in field)
        {
            if (Knowledge.Find(member) is not { } entry || !entry.Has(fact)) { stale[count++] = member; }
        }
        for (var i = 0; i < count; i++) { field.Remove(stale[i]); }
    }
    private bool DamageEvents(ObjectReference attacker)
    {
        return Event("ON_UNDER_ATTACK", attacker) && Event("ON_SPOTTED_BY_ENEMY", attacker) && Event("ON_INJURED", attacker);
    }
    private void WriteEventDiagnostics(BinaryWriter writer)
    {
        writer.Write(_diedEvent);
        writer.Write(_eventTicks.Count);
        foreach (var entry in _eventTicks.OrderBy(e => e.Key, StringComparer.Ordinal)) { writer.Write(entry.Key); writer.Write(entry.Value); }
        foreach (var set in new[] { _detectedEvents, _spottedEvents })
        {
            writer.Write(set.Count);
            foreach (var r in set.OrderBy(r => r.Index)) { writer.Write(r.Index); writer.Write(r.Generation); }
        }
    }
}
