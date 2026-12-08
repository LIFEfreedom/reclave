using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game.Characters;

namespace Reclave.Game.Server.AI;

/// <summary>Серверное ядро GC:100B4740. Физику выполняет CharacterStep из обычного ControlFrame.</summary>
public sealed partial class AiCore
{
    public CharacterObject Owner { get; }
    private ServerWorld World => Owner.World;
    private AiConfiguration Config => Owner.Ai;
    public AiDevices Devices { get; }
    public AiKnowledge Knowledge { get; }
    public int Tick { get; private set; }
    public int Activation { get; private set; }
    public int Lod { get; private set; } = 3;
    public int LodUntil { get; private set; }
    private int _priority = -1;
    public int PriorityCache => _priority;
    public byte Priority
    {
        get
        {
            if (_priority <= 0 || _priority >= 255 || Tick % 10 == 0) { UpdatePriority(); }
            return (byte)_priority;
        }
    }
    public int Cost { get; private set; }
    public AiBehaviourKind Behaviour { get; private set; }
    public Vector3 PreviousPosition { get; private set; }
    public ObjectReference Target { get; private set; } = ObjectReference.None;
    private int _lastTick = -1, _activationTick, _destroyTimer, _lifeTimer;
    private bool _started, _initialized;
    private float _heading;
    private Vector3 _noise = Invalid;
    // ReviewV4 A4-3: reusable Observe snapshot, mirroring _eventsSnapshot - synchronous Sends during
    // the scan can grow knowledge, so the pass cannot iterate the live collection (see #180).
    private AiKnowledgeEntry[] _observeSnapshot = [];
    private int _noiseUntil = -1, _investigateUntil = -1;
    private bool _investigating, _noiseTurning;
    private static Vector3 Invalid => new(float.MaxValue);
    public bool Active => Activation >= 2;
    public bool SupportsGroundBehaviour => Behaviour is >= AiBehaviourKind.Survive and <= AiBehaviourKind.Lead;
    private bool CanDeactivate => Config.CoreType is not ("DRAGON" or "DURZU" or "VATAR" or "ZURANA");
    private bool HasAlliedPlayer
    {
        get
        {
            var service = AiWorld.Of(World);
            for (var i = 0; i < service.PlayerCount; i++)
            { var player = service.PlayerAt(i); if (AiWorld.Valid(player) && AiKnowledge.Ally(Owner.Team, player.Team)) { return true; } }
            return false;
        }
    }
    /// <summary>Р15+: с живой целью не гаснем вовсе — идём в последнюю виденную точку, стоим лишь если путь невозможен; сдача только без цели.</summary>
    private bool HoldsLiveTarget() => Resolve(EngageTarget) is CharacterObject engaged && !engaged.IsDead
        || Resolve(Target) is CharacterObject observed && !observed.IsDead;
    public AiCore(CharacterObject owner) { Owner = owner; Devices = new() { Owner = owner }; Knowledge = new(this); }
    public void Spawn()
    {
        _idleVoice = -1; _seenVoice = _seenFarVoice = _battleVoice = _noiseVoice = false;
        ClearScript(); ResetEvents(); _scriptSender = _scriptActivator = ObjectReference.None; Release(); Knowledge.Clear(); Tick = InitialTick(() => World.RandomFraction("AiCore.Spawn.1", Owner.Index)); _lastTick = -1; _started = _initialized = false;
        Activation = Config.AlwaysActive || Owner.PlayerNumber >= 0 ? 4 : 0;
        Lod = 3; LodUntil = 0; Cost = 0; _priority = -1; Target = ObjectReference.None;
        PreviousPosition = Position; _heading = Config.DefaultHeading ?? Owner.Motion.Look.Z;
        _activationTick = _lookTicks = 0; _lookGoal = _heading; _looking = false;
        _previousSpeed = _previousCoefficient = -1;
        _destroyTimer = Config.Seconds("AI_DESTROYTIMER"); _lifeTimer = Config.Seconds("AI_LIFETIMER");
        _wraithAttacks = (int)Config.Number("AI_WRAITHATTACKS", -1); _wraithLifeDrain = _wraithContactPending = false;
        ResetDurzuSpawn();
        ResetZuranaSpawn();
        _noise = Invalid; _noiseUntil = _investigateUntil = -1; _investigating = _noiseTurning = false;
        foreach (var weapon in _weapons) { weapon.Reset(); }
        SetPersonality(Enum.TryParse<AiPersonalityKind>(Config.Text("AI_PERSONALITY"), true, out var personality) ? personality : AiPersonalityKind.Normal);
        SetBehaviour(Config.Behaviour);
    }
    public void Wake(int activation = 2)
    {
        if (Activation == 4) { return; }
        if (activation == 2 || activation == 3 && Activation != 3) { _activationTick = World.Tick; }
        Activation = Config.AlwaysActive || Owner.PlayerNumber >= 0 ? 4 : activation;
    }
    public void Release()
    { ResetPath(); AiWorld.Of(World).Release(new(Owner.Index, Owner.Generation)); Devices.Reset(); }
    public void Died(int killer = -1)
    {
        VatarDied();
        ClearScript(); Release(); Activation = 0; Knowledge.Clear(); Target = EngageTarget = ObjectReference.None;
        WraithState = WraithPhase.Idle; WraithTarget = _wraithArea = ObjectReference.None; _wraithReturning = false;
        if (!_diedEvent) { _diedEvent = true; Event("ON_DIE", World.Reference(killer), allowDead: true); }
    }
    public static int InitialTick(Func<double> random) => (int)(random() * 100);
    public bool Refresh(bool passive)
    {
        var service = AiWorld.Of(World);
        if (_lastTick == World.Tick) { return passive || Active || ScriptBusy; }
        _lastTick = World.Tick;
        if (!AiWorld.Valid(Owner)) { Died(); return false; }
        if (!_started)
        {
            _started = true; PreviousPosition = Position;
            // Путь/ведущий могут стоять после NPC в реестре; приказы Startup накладываются после сброса поведения.
            if (Behaviour != AiBehaviourKind.Zurana) { SetBehaviour(Behaviour, _argument); }
            if (!Startup()) { return false; }
        }
        if (passive) { Activation = 4; }
        else if (!Active && !ScriptBusy && World.Tick % 10 == 0) { WakeCheck(service); }
        // GC:100AD070 допускает сценарный блок независимо от активации ядра.
        if (!passive && !Active && !ScriptBusy) { return false; }
        var firstRefresh = !_initialized;
        if (firstRefresh)
        {
            _initialized = true;
            RefreshWeapons(initial: true);
            // GC:100B4740: уведомляются только ядра, уже вошедшие в список обновления.
            foreach (var other in service.Register(Owner))
            {
                World.Send(other.Index, new ObjectMessage(0x6013, Sender: Owner.Index));
            }
        }
        Tick++; Cost = passive ? 0 : 1;
        if (!passive || Tick % 10 == 0) { Knowledge.Tick(Tick); }
        if (firstRefresh)
        {
            foreach (var c in service.Characters)
            {
                if (Knowledge.ShouldRemember(c)) { Knowledge.Entry(c); }
            }
        }
        else if (Tick % 10 == 0)
        {
            // ReviewV4 #242 (#180): index loop over the players - Players allocates a Where per call.
            for (var i = 0; i < service.PlayerCount; i++)
            {
                var c = service.PlayerAt(i);
                if (AiWorld.Valid(c) && Knowledge.ShouldRemember(c)) { Knowledge.Entry(c); }
            }
        }
        if (passive)
        {
            UpdateIntensity(); PreviousPosition = Position; World.DiagnosticAiCompleted?.Invoke(Owner.Index); return true;
        }
        _flightVelocity = null; _dragonPosition = null; _dragonDeathMatrix = null;
        Devices.BeginTick();
        _movedThisTick = false;
        if (!service.Enabled)
        { if (WraithFlight || DurzuSpawnFlying) { _flightVelocity = Vector3.Zero; } Devices.Move(Vector3.Zero); PreviousPosition = Position; World.DiagnosticAiCompleted?.Invoke(Owner.Index); return true; }
        var specialWorld = World.WorldNumber; var specialLife = Lifetime;
        if (DurzuRefresh())
        { if (!Continuation(specialWorld, specialLife)) { return false; } PreviousPosition = Position; World.DiagnosticAiCompleted?.Invoke(Owner.Index); return true; }
        if (Tick % 10 == 0 && World.Tick > LodUntil)
        {
            var allied = HasAlliedPlayer;
            SetLod(LodFromCost(service.PreviousCost, allied));
        }
        if (CanDeactivate && Activation == 3 && World.Tick % 10 == 0 && !SeesAnyPlayer(service)
            && !HoldsLiveTarget() && (World.Tick - _activationTick > Config.ActivationTicks || Lod < 3))
        { Activation = 1; Release(); Devices.Move(Vector3.Zero); return false; }
        if (!PerceptionEvents()) { return false; }
        if (!ScriptBusy && !service.ScriptOnly && _combat is null && Resolve(_forcedTarget) is null
            && !(WraithCore && Behaviour == AiBehaviourKind.Wraith)) { Observe(); }
        UpdateIntensity();
        RefreshWeapons();
        var scripted = ScriptAction();
        Devices.Context = "weapon";
        Weapon?.Tick();
        Devices.Context = "behaviour";
        if (WraithCore) { WraithLifeTimer(); }
        if (!scripted && !service.ScriptOnly && Lod > 0 && Behaviour == AiBehaviourKind.Wraith && WraithCore) { WraithAction(); }
        else if (!scripted && !service.ScriptOnly && Lod > 0 && Behaviour == AiBehaviourKind.Dragon && FlyerCore) { DragonAction(); }
        else if (!scripted && !service.ScriptOnly && Lod > 0 && Behaviour == AiBehaviourKind.Durzu && DurzuCore) { DurzuAction(); }
        else if (!scripted && !service.ScriptOnly && Lod > 0 && Behaviour == AiBehaviourKind.Vatar && VatarCore) { VatarAction(); }
        else if (!scripted && !service.ScriptOnly && Lod > 0 && Behaviour == AiBehaviourKind.Zurana && ZuranaCore) { ZuranaAction(); }
        else if (!scripted && !service.ScriptOnly && Lod > 0 && SupportsGroundBehaviour) { TakeAction(); }
        else if (!scripted)
        {
            if (service.ScriptOnly) { Devices.Look(0, 0); }
            Devices.Move(Vector3.Zero);
        }
        Timers();
        if (!_movedThisTick) { _previousCoefficient = _previousSpeed = -1; }
        if (Owner.IsDestroyed) { return false; }
        PreviousPosition = Position; service.AddCost(Cost); World.DiagnosticAiCompleted?.Invoke(Owner.Index);
        return true;
    }
    // ReviewV4 #242 (#180): out of Refresh - the compiler hoisted this lambda's closure to the
    // method entry, so every tick of every AI paid 32 B for a check that runs once in 10 ticks.
    private void WakeCheck(AiWorld service)
    {
        var players = service.Players.ToArray();
        if (ShouldWake(Activation, World.Tick, false, Position, Config.ActivationRange,
            players.Select(Knowledge.Position), i => Knowledge.Los(players[i]))) { Wake(); }
    }
    // ReviewV4 #242 (#180): Players.Any(Knowledge.Los) without the Where and the method-group delegate.
    private bool SeesAnyPlayer(AiWorld service)
    {
        for (var i = 0; i < service.PlayerCount; i++)
        {
            var player = service.PlayerAt(i);
            if (AiWorld.Valid(player) && Knowledge.Los(player)) { return true; }
        }
        return false;
    }
    private void Timers()
    {
        if (Tick % 10 == 0) { _injured = false; }
        if (_destroyTimer == 0) { Died(); if (!Owner.IsDestroyed) { World.Destroy(Owner.Index); } return; }
        if (_destroyTimer > 0) { _destroyTimer--; }
        if (_lifeTimer < 0) { return; }
        if (_lifeTimer > 0) { _lifeTimer--; return; }
        var drain = _wraithLifeDrain ? (Amount: 1000, Period: 1) : Config.LifeDrain;
        if (drain.Amount != 0 && Tick % drain.Period == 0) { Owner.AiDrain(drain.Amount); }
    }
    public static int LodFromCost(int cost, bool allied) => Math.Min(3, (cost < 21 ? 3 : cost < 41 ? 2 : cost < 61 ? 1 : 0) + (allied ? 1 : 0));
    private Func<double>? _rngLod;
    public void SetLod(int lod, bool force = false)
    {
        // ReviewV4 #242 (#180): cached delegate - SetLod runs every 10 ticks of every active AI.
        var next = LodTransition(lod, Lod, LodUntil, World.Tick, force,
            _rngLod ??= () => World.RandomFraction("AiCore.SetLod.1", Owner.Index));
        Lod = next.Lod; LodUntil = next.Until;
    }
    public static (int Lod, int Until) LodTransition(int requested, int current, int until, int tick, bool force, Func<double> random)
    {
        if (requested == current || !force && tick <= until) { return (current, until); }
        var lod = requested;
        var (min, max) = lod switch { 1 => (20, 100), 2 => (50, 100), 3 => (100, 200), _ => (10, 60) };
        return (lod, (int)((float)(tick + min) + random() * (max - min)));
    }
    public static byte CalculatePriority(Vector3 position, IReadOnlyList<Vector3> cameras, AiBehaviourKind behaviour, bool playerLeader, bool melee, bool zale)
    {
        if (zale) { return 255; }
        float proximity = 0;
        foreach (var camera in cameras)
        {
            var distance = AiPerception.DistanceSquared(position, camera);
            if (distance < 1000000) { proximity = (float)(1 - distance * .000001 + proximity); }
        }
        if (cameras.Count > 1) { proximity = (float)((double)proximity / cameras.Count); }
        var bonus = behaviour switch
        {
            AiBehaviourKind.Engage or AiBehaviourKind.Ambush => melee ? 128 : 64,
            AiBehaviourKind.Avoid => 128,
            AiBehaviourKind.Follow or AiBehaviourKind.Guard or AiBehaviourKind.Lead when playerLeader => 127,
            _ => 0,
        };
        return (byte)Math.Clamp((int)((double)proximity * 128 + bonus), 0, 255);
    }
    private void UpdatePriority()
    {
        if (!Active) { _priority = 0; return; }
        var service = AiWorld.Of(World); _priorityCameras.Clear();
        for (var i = 0; i < service.PlayerCount; i++)
        { var player = service.PlayerAt(i); if (AiWorld.Valid(player)) { _priorityCameras.Add(Knowledge.Eye(player)); } }
        _priority = CalculatePriority(Position, _priorityCameras, _combat ?? Behaviour,
        Resolve(_leader)?.PlayerNumber >= 0, Owner.AiMeleeAttack, string.Equals(Owner.Name, "ZALE", StringComparison.OrdinalIgnoreCase));
    }
    private readonly List<Vector3> _priorityCameras = [];
    public static bool ShouldWake(int activation, int tick, bool scriptBusy, Vector3 own, float range,
        IEnumerable<Vector3> players, Func<int, bool> los)
    {
        if (scriptBusy) { return true; }
        if (tick % 10 != 0) { return false; }
        var i = 0;
        foreach (var player in players)
        { if (activation != 1 ? AiPerception.DistanceSquared(own, player) < (double)range * range : los(i)) { return true; } i++; }
        return false;
    }
    private void Observe()
    {
        var forced = Resolve(_forcedTarget) is not null;
        Target = forced ? _forcedTarget : ObjectReference.None;
        if (_observeSnapshot.Length < Knowledge.Entries.Count) { _observeSnapshot = new AiKnowledgeEntry[Knowledge.Entries.Count]; }
        var observeCount = Knowledge.CopyEntries(_observeSnapshot);
        for (var observeIndex = 0; observeIndex < observeCount; observeIndex++)
        {
            var entry = _observeSnapshot[observeIndex];
            var target = Resolve(entry.Target);
            if (target is null || !Knowledge.Enemy(target)) { continue; }
            if (Knowledge.Spotted(target))
            {
                if (!forced && (Target.Index < 0 || Vector3.DistanceSquared(Position, Knowledge.Position(target)) < Vector3.DistanceSquared(Position, Knowledge.Position(Resolve(Target)!))))
                { Target = entry.Target; }
            }
            else if (Target.Index < 0 && Knowledge.Detected(target)) { Noise(Knowledge.Position(target)); }
        }
    }
    /// <summary>GC:100ABEA0, mode 0: every core of the update list (100B4740) that is a team ally
    /// (100A2DF0/100A2D50) and either a FRIEND in our knowledge (100B2850, no entry - no friend) or
    /// nearer than 400 with a clear trace (100A8380, no knowledge entry made). The port walked only its
    /// own knowledge, where an unnamed ally never is, so a fight raised no one around it.</summary>
    public void Alert(CharacterObject target)
    {
        if (!Knowledge.Enemy(target)) { return; }
        var service = AiWorld.Of(World);
        for (var i = 0; i < service.RegisteredCount; i++)
        {
            if (World.Resolve(service.RegisteredAt(i)) is not (>= 0 and var index) || World[index] is not CharacterObject ally
                || ally == Owner || !AiWorld.Valid(ally) || !AiKnowledge.Ally(Owner.Team, ally.Team)) { continue; }
            if (Knowledge.KnownFriend(ally)
                || Vector3.DistanceSquared(Position, Knowledge.Position(ally)) < 160000 && Knowledge.Trace(ally))
            { World.Send(ally.Index, new ObjectMessage(0x6002, target.Index, Sender: Owner.Index)); }
        }
    }
    internal void PerceptionAlert(CharacterObject target)
    { Alert(target); SeenVoice(target); }
    public bool Message(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case 0x6300 when ZuranaCore: _zuranaShieldEnabled = message.Param0 == 1; return true;
            case 0x6400: return DragonCommand(message.Data as string) || VatarCommand(message.Data as string) || ZuranaCommand(message.Data as string);
            case 0x6401: return DurzuSpawnCore && AiWorld.Valid(Owner) && !DurzuSpawnFrozen && !DurzuSpawnFlying;
            case 0x6013 when World[message.Sender] is CharacterObject c && c != Owner:
                if (Knowledge.ShouldRemember(c)) { Knowledge.Entry(c); }
                DurzuNewCharacter(c); return true;
            case 0x6002 when World[message.Param0] is CharacterObject target:
                if (AiKnowledge.Ally(Owner.Team, target.Team) && !Knowledge.Enemy(target))
                {
                    // #143 (Р15): союзнику — только DETECTED, без HOSTILE и без шума (ReviewV3 #175).
                    Knowledge.Entry(target).Set(AiFact.Detected, true);
                }
                else
                {
                    // ReviewV4 #237 (A4-2, GC:100B0065-100B0136): a stranger's alert sets
                    // 0x88 (Detected|Hostile) unconditionally, like the original; the noise
                    // (100A69F0) follows only the team function 100A2C40 - never the HOSTILE
                    // fact just set, which the instance Enemy() would otherwise count and
                    // send every civilian to investigate strangers.
                    var entry = Knowledge.Entry(target);
                    entry.Set(AiFact.Detected, true);
                    entry.Set(AiFact.Hostile, true);
                    if (AiKnowledge.Enemy(Owner.Team, target.Team)) { Noise(Knowledge.Position(target)); }
                }
                return true;
            case 0x6014 when Owner.Team == -2:
                World.Send(Owner.Index, new ObjectMessage(GameMessages.SetTeam, -3)); return true;
            case 0x6018: Died(); return true;
            case GameMessages.AiImpulse:
                return DispatchImpulse(message);
        }
        return false;
    }
    public void Damage(int attacker)
    {
        if (!_seenVoice) { Speak(66, 20); }
        _injured = true;
        Wake(); SetLod(3, true);
        if (World[attacker] is not CharacterObject c || c == Owner || !AiWorld.Valid(c))
        { DamageEvents(ObjectReference.None); return; }
        if (Owner.Team == -2)
        {
            var allies = AiWorld.Of(World).Characters.Where(Knowledge.Friend).ToArray();
            World.Send(Owner.Index, new ObjectMessage(GameMessages.SetTeam, -3));
            foreach (var ally in allies)
            {
                if (Vector3.DistanceSquared(Position, Knowledge.Position(ally)) < Config.ActivationRange * Config.ActivationRange && Knowledge.Los(ally))
                { World.Send(ally.Index, new ObjectMessage(0x6014, attacker, Sender: Owner.Index)); }
            }
        }
        if (Knowledge.Enemy(c))
        {
            // GC:100AC1B0: шум и ленивый Detected исполняются до установки фактов урона.
            Noise(Knowledge.Position(c));
            var reference = World.Reference(c.Index);
            if (!Knowledge.Entries.Any(entry => entry.Target == reference) || !Knowledge.Detected(c))
            {
                Alert(c);
                if (_detectedEvents.Add(reference) && !Event("ON_ENEMY_DETECTED", reference)) { return; }
            }
            Knowledge.Entry(c).Set(DamageFacts, true);
        }
        _seenVoice = _noiseVoice = true;
        DamageEvents(World.Reference(attacker));
    }
    public static AiFact DamageFacts => AiFact.Detected | AiFact.Hostile | AiFact.Attacking;
    private void Noise(Vector3 position)
    {
        // GC:100A69F0: таймер обновляется до начала поворота даже для прежней точки.
        if (!_investigating && !_noiseTurning && position != Invalid)
        {
            _noiseVoice = false;
            _noiseUntil = Config.ReactionTicks * (4 + (int)(World.RandomFraction("AiCore.Noise.1", Owner.Index) * 3));
        }
        if (_noise == Invalid || Vector3.DistanceSquared(_noise, position) > 10000) { _noise = position; }
    }
    internal void DetectedNoise(CharacterObject target)
    { if (Knowledge.Enemy(target)) { Noise(Knowledge.Position(target)); } }
    private Vector3 Position => World.WorldMatrix(Owner.Index).Translation;
    private CharacterObject? Resolve(ObjectReference reference) => World.Resolve(reference) is var index and >= 0
        && World[index] is CharacterObject c && AiWorld.Valid(c) ? c : null;
    public static float AngleTo(Vector3 from, Vector3 to, float heading)
        => (float)AiPerception.Angle(from, to, heading);
}
