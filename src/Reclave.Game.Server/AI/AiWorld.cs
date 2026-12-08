using Reclave.Engine.Server;
using Reclave.Engine;
using System.Numerics;
using Reclave.Formats.Registry;
using Reclave.Game.Server.Navigation;
using Reclave.Game.Characters;

namespace Reclave.Game.Server.AI;

/// <summary>Ресурсы ИИ принадлежат уровню; служба мира переживает загрузку, её содержимое — нет.</summary>
public sealed class AiWorld
{
    private readonly ServerWorld _world;
    private readonly bool _defaultScriptOnly;
    private int _number = -1, _tick = -1, _cost;
    private readonly Dictionary<ObjectReference, Vector3> _previous = [];
    private readonly Dictionary<ObjectReference, Vector3> _motion = [];
    private readonly List<ObjectReference> _registered = [];
    private readonly List<CharacterObject> _characters = [], _players = [];
    private readonly List<ObjectReference> _stale = [];
    public int PreviousCost { get; private set; }
    public AiActivity Pursuits { get; private set; } = new(3, 20);
    public AiActivity EnemyMelee { get; private set; } = new(3, 5);
    public AiActivity AllyMelee { get; private set; } = new(3, 5);
    public PathfindingWorld? Paths { get; private set; }
    public bool Enabled { get; set; } = true;
    public bool MoveEnabled { get; set; } = true;
    public bool ScriptOnly { get; set; }
    public int PursuitCount { get; private set; } = 3;
    public int MeleeCount { get; private set; } = 3;

    private AiWorld(ServerWorld world)
    {
        _world = world;
        var registry = Path.Combine(world.Files.Sbz1Directory, "registry", "Sv.xrg");
        if (File.Exists(registry))
        {
            foreach (var key in RegistryText.Load(registry).Children) { Configure(key.Key, key.Value); }
        }
        _defaultScriptOnly = ScriptOnly;
    }
    public static AiWorld Of(ServerWorld world)
    {
        var ai = world.Service(static w => new AiWorld(w));
        if (ai._number != world.WorldNumber) { ai.Reset(); }
        if (ai.Paths is null && world.Navigation is { } navigation) { ai.Paths = new(navigation); }
        if (ai._tick != world.Tick)
        {
            ai.PreviousCost = ai._tick == world.Tick - 1 ? ai._cost : 0;
            ai._cost = 0; ai._tick = world.Tick;
            // ReviewV6 #267 (A6-1): buffers are reused between ticks - the LINQ
            // rebuild (OfType/Where/ToArray/Concat) cost ~0.9 KB per combat tick.
            ai._characters.Clear(); ai._players.Clear();
            ai._motion.Clear();
            ai._stale.Clear();
            foreach (var reference in ai._previous.Keys)
            {
                if (world.Resolve(reference) < 0
                    || world[reference.Index] is CharacterObject stale && !Valid(stale)) { ai._stale.Add(reference); }
            }
            for (var i = 0; i < ai._stale.Count; i++) { ai._previous.Remove(ai._stale[i]); }
            for (var index = 1; index < WorldLimits.Objects; index++)
            {
                if (world[index] is not { } obj) { continue; }
                var track = obj is EnginePathObject;
                if (obj is CharacterObject character && Valid(character))
                {
                    ai._characters.Add(character);
                    if (character.PlayerNumber >= 0 && world.PlayerOfObject(character.Index) is { Client: >= 0 }) { ai._players.Add(character); }
                    track = true;
                }
                if (!track) { continue; }
                var reference = world.Reference(index); var position = world.WorldMatrix(index).Translation;
                ai._motion[reference] = position - ai._previous.GetValueOrDefault(reference, position);
                ai._previous[reference] = position;
            }
        }
        return ai;
    }
    public void Configure(string key, string value)
    {
        switch (key.ToUpperInvariant())
        {
            case "AI_NUMPURSUITS": PursuitCount = Math.Max(0, KeyFlags.Number(value)); Pursuits = new(PursuitCount, 20); break;
            case "AI_NUMMELEE": MeleeCount = Math.Max(0, KeyFlags.Number(value) + 1); EnemyMelee = new(MeleeCount, 5); AllyMelee = new(MeleeCount, 5); break;
            case "CHAR_AI": Enabled = KeyFlags.Number(value) != 0; break;
            case "AI_SCRIPTONLY": ScriptOnly = KeyFlags.Number(value) != 0; break;
            case "CHAR_MOVE": MoveEnabled = KeyFlags.Number(value) != 0; break;
        }
    }
    public void Reset()
    {
        // Р15: режим катсцены 0x1008 не блокирует бой в следующем мире.
        ScriptOnly = _defaultScriptOnly;
        _number = _world.WorldNumber; _tick = -1; _cost = PreviousCost = 0;
        _previous.Clear(); _motion.Clear(); _registered.Clear(); _characters.Clear(); _players.Clear();
        Paths = _world.Navigation is { } navigation ? new(navigation) : null;
        Pursuits = new(PursuitCount, 20); EnemyMelee = new(MeleeCount, 5); AllyMelee = new(MeleeCount, 5);
    }
    internal void AddCost(int cost) => _cost += cost;
    internal CharacterObject[] Register(CharacterObject owner)
    {
        // GC:100B4740: список дополняется при первом разрешённом Refresh, а не по индексу объекта.
        _registered.RemoveAll(reference => _world.Resolve(reference) < 0);
        var reference = _world.Reference(owner.Index);
        if (!_registered.Contains(reference)) { _registered.Add(reference); }
        return _registered.Where(r => r != reference).Select(r => _world[r.Index]).OfType<CharacterObject>().ToArray();
    }
    // GC:100ABEA0 walks this list (the alert), in registration order.
    internal int RegisteredCount => _registered.Count;
    internal ObjectReference RegisteredAt(int index) => _registered[index];
    public IEnumerable<CharacterObject> Characters => _characters.Where(Valid);
    // ReviewV6 #267 (A6-1, plan item 3): index access for the settled-tick loops -
    // Characters/Players above allocate a Where enumerator on every call.
    public int PlayerCount => _players.Count;
    public CharacterObject PlayerAt(int index) => _players[index];
    public IEnumerable<CharacterObject> Players => _players.Where(Valid);
    public Vector3 Motion(ServerObject c)
    {
        var reference = _world.Reference(c.Index);
        var motion = _motion.GetValueOrDefault(reference);
        if (c is not EnginePathObject) { return motion; }
        // Путь может обновиться между двумя NPC; начальная выборка мира ещё не содержит его шаг.
        var position = _world.WorldMatrix(c.Index).Translation;
        return motion + (position - _previous.GetValueOrDefault(reference, position));
    }
    public static bool Valid(CharacterObject c) => !c.IsDestroyed && !c.IsDead && !c.IsWaitingToSpawn
        && !c.IsWaitingForPlace && (c.Core.Flags & CharacterFlags.Noclip) == 0;
    public void Release(ObjectReference owner)
    { Pursuits.Release(owner); EnemyMelee.Release(owner); AllyMelee.Release(owner); }
    public void WriteDiagnostics(BinaryWriter writer)
    {
        writer.Write(_number); writer.Write(_tick); writer.Write(_cost); writer.Write(PreviousCost);
        writer.Write(Enabled); writer.Write(MoveEnabled); writer.Write(ScriptOnly);
        foreach (var dictionary in new[] { _previous, _motion })
        {
            writer.Write(dictionary.Count);
            foreach (var pair in dictionary.OrderBy(p => p.Key.Index))
            { writer.Write(pair.Key.Index); writer.Write(pair.Key.Generation); AiCore.WritePoint(writer, pair.Value); }
        }
        Paths?.GridPlaces.WriteDiagnostics(writer); Paths?.GraphPlaces.WriteDiagnostics(writer);
        writer.Write(_registered.Count);
        foreach (var reference in _registered) { writer.Write(reference.Index); writer.Write(reference.Generation); }
    }
}
