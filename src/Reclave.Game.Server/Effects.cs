using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server;

/// <summary>The data that follows an effect from its weapon to the object it creates.</summary>
public sealed record EffectPassport : ObjectSpawnData
{
    public RpgChar? Character { get; init; }

    public RpgItem? Weapon { get; init; }

    public CollisionInfo? Collision { get; init; }

    public float Fraction { get; init; } = 1;

    public int SpeedMode { get; init; }

    public int WeaponDamage { get; init; }

    public DamageType WeaponDamageType { get; init; }

    public string? DamageEffect { get; init; }

    public ObjectReference Target { get; init; } = ObjectReference.None;

    public RpgItem? MuzzleWeapon { get; init; }

    public ObjectReference Exclude0 { get; init; } = ObjectReference.None;

    public ObjectReference Exclude1 { get; init; } = ObjectReference.None;
}

/// <summary>
/// The shared lifetime, model words and sounds of <c>Ext_Model</c> and its effect subclasses (keys
/// GC:100DD0B0): the words the client builds the animation state from lie as the original's
/// (<see cref="ExtModelWords"/>), RENDERFLAGS and RANDPERMODEL are core flags (<see cref="ExtModelObjectFlags"/>).
/// </summary>
public class ExtModelObject : ServerObject
{
    private static readonly ImmutableArray<string> RenderFlagNames = ["NoRot", "ZRot"];

    private readonly string?[] _randomModels = new string?[3];
    private readonly int[] _randomModelCounts = new int[3];
    private int _duration = -1;
    private int _destroyDelay;
    private bool _randomAnimation;
    private int? _loop0;
    private int? _loop1;
    private string? _spawnSound;

    public int DurationTicks => _duration;

    public int DestroyDelayTicks => _destroyDelay;

    public EffectPassport? Passport { get; private set; }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_duration); writer.Write(_destroyDelay); writer.Write(Passport is not null);
        if (Passport is not { } passport) { return; }
        var character = passport.Character is null ? null
            : World.Objects.OfType<CharacterObject>().FirstOrDefault(obj => ReferenceEquals(obj.Rpg, passport.Character));
        Reference(character is null ? ObjectReference.None : World.Reference(character.Index));
        writer.Write(passport.Character?.Name ?? ""); writer.Write(passport.Weapon?.Name ?? "");
        writer.Write(passport.Fraction); writer.Write(passport.SpeedMode);
        writer.Write(passport.WeaponDamage); writer.Write((int)passport.WeaponDamageType);
        writer.Write(passport.DamageEffect ?? ""); writer.Write(passport.MuzzleWeapon?.Name ?? "");
        Reference(passport.Target); Reference(passport.Exclude0); Reference(passport.Exclude1);
        writer.Write(passport.Collision.HasValue);
        if (passport.Collision is { } hit)
        {
            writer.Write(hit.IsHit); writer.Write(hit.Object); writer.Write(hit.Time); writer.Write(hit.Distance);
            Point(hit.Point); Point(hit.Velocity); Point(hit.Plane.Normal); writer.Write(hit.Plane.D);
            writer.Write(hit.Node); writer.Write(hit.HitCode);
        }
        void Reference(ObjectReference reference) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        void Point(Vector3 point) { writer.Write(point.X); writer.Write(point.Y); writer.Write(point.Z); }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "DURATION":
                _duration = EffectKeys.RandomTicks(World, value);
                return true;
            case "DESTROYDELAY":
                _destroyDelay = KeyFlags.Ticks(value);
                return true;
            case "ANIMATTR0":
            case "ANIMATTR1":
                Core.SetData(ExtModelWords.AnimationAttributes + key[8] - '0', BitConverter.SingleToInt32Bits(ObjectPlacement.ParseFloat(value)));
                return true;
            case "RENDERFLAGS":
                var renderFlags = KeyFlags.Parse(value, RenderFlagNames);
                Core.Flags &= ~(ExtModelObjectFlags.NoRotation | ExtModelObjectFlags.ZRotation);
                Core.Flags |= ((renderFlags & 1) != 0 ? ExtModelObjectFlags.NoRotation : 0) | ((renderFlags & 2) != 0 ? ExtModelObjectFlags.ZRotation : 0);
                return true;
            case "RANDANIM0":
                _randomAnimation = true;
                return true;
            case "RANDPERMODEL":
                // The original's branch falls through to RANDANIM0's: the seed is drawn as well.
                Core.Flags |= ExtModelObjectFlags.RandomPerModel;
                _randomAnimation = true;
                return true;
            case "SOUND_SPAWN":
                _spawnSound = value;
                return true;
            case "SOUND_LOOP0":
                _loop0 = World.SoundNumber(value);
                return true;
            case "SOUND_LOOP1":
                _loop1 = World.SoundNumber(value);
                return true;
        }

        if (key.Length == 7 && key.StartsWith("COLORS", StringComparison.Ordinal) && key[6] is >= '0' and <= '3')
        {
            Core.SetData(ExtModelWords.Colors + key[6] - '0', ~KeyFlags.Number(value));
            return true;
        }

        if (key.StartsWith("RANDMODEL", StringComparison.Ordinal))
        {
            var slot = key.Length == 9 ? 0 : key.Length == 10 && key[9] is >= '0' and <= '2' ? key[9] - '0' : -1;
            if (slot >= 0)
            {
                var comma = value.LastIndexOf(',');
                _randomModels[slot] = (comma < 0 ? value : value[..comma]).Trim();
                _randomModelCounts[slot] = Math.Max(1, comma < 0 ? 1 : KeyFlags.Number(value[(comma + 1)..]));
                return true;
            }
        }

        return ModelKeys.Evaluate(this, key, node) || base.OnEvalKey(key, node);
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        Passport = data as EffectPassport;
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        for (var slot = 0; slot < _randomModels.Length; slot++)
        {
            if (_randomModels[slot] is not { Length: > 0 } name)
            {
                continue;
            }

            var number = 1 + (int)(World.RandomFraction() * _randomModelCounts[slot]);
            ModelKeys.SetModel(this, slot, World.Resources.Model(name + number), physics: false);
        }

        // +332 = rand(): 15 bits, 0 … 32 767, from the world's generator.
        if (_randomAnimation)
        {
            Core.Anim0 = (short)World.Random(32768);
        }

        // +336 is the u16 of the DURATION ticks the client reads as time1; without DURATION it stays
        // 0 (time1 0, the fade-out never comes) while the lifetime below keeps its own −1.
        Core.Anim2 = _duration < 0 ? (short)0 : unchecked((short)(ushort)_duration);
        if (_loop0 is { } loop0)
        {
            Core.Sound0 = (ushort)loop0;
        }

        if (_loop1 is { } loop1)
        {
            Core.Sound1 = (ushort)loop1;
        }

        if (_spawnSound is { Length: > 0 })
        {
            World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(_spawnSound));
        }

        if (_duration < 0 && ClassName.Equals("Ext_Model", StringComparison.OrdinalIgnoreCase))
        {
            Core.Flags |= ObjectFlags.NoRefresh;
        }
    }

    protected override void OnRefresh()
    {
        if (_duration >= 0 && World.Tick - Core.AnimationTick > _duration)
        {
            OnLifetimeEnded();
        }
    }

    // GC:100DA920 → 10027C00: 0x1012 sets COLORS3, the word the model's render parameter is.
    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == GameMessages.ModelParameter)
        {
            Core.SetData(ExtModelWords.Colors + 3, ~message.Param0);
            return 1;
        }

        return base.OnMessage(message);
    }

    protected virtual void OnLifetimeEnded() => World.Destroy(Index);
}

/// <summary>An effect that carries damage and its optional victim effect.</summary>
public class DamageObject : ExtModelObject
{
    private int _amount;
    private DamageType _type;
    private string? _damageEffect;

    public DamageInfo Damage { get; private set; } = new(0, DamageType.None);

    public string? DamageEffect => _damageEffect;

    public int DamageInterval { get; private set; }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "DAMAGE":
                EffectKeys.Damage(node.Value, out _amount, out _type, out var interval);
                DamageInterval = interval;
                return true;
            case "DAMAGE_EFFECT":
                _damageEffect = node.Value.Trim();
                return true;
            case "SHOCKWAVE":
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        var passport = Passport;
        var amount = _amount + (passport?.WeaponDamage ?? 0);
        var type = _type | (passport?.WeaponDamageType ?? DamageType.None);
        if (passport is { Character: { } character, Weapon: { } weapon })
        {
            var skill = weapon.Skill == "-1" ? 255 : character.Skill(weapon.Skill);
            amount = (int)((long)amount * skill / 255);
        }

        _damageEffect = string.IsNullOrEmpty(_damageEffect) ? passport?.DamageEffect : _damageEffect;
        Damage = new DamageInfo((ushort)Math.Clamp(amount, 0, ushort.MaxValue), type);
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == GameMessages.Interrupt)
        {
            World.Destroy(Index);
            return 1;
        }

        return base.OnMessage(message);
    }
}

/// <summary>A one-shot model effect that sends its shockwave and camera shake when it appears.</summary>
public class ExplosionObject : DamageObject
{
    private float _range;
    private float _force;
    private int _shockDamage;
    private DamageType _shockType;
    private CameraShakeInfo _shake;
    private float _radius;
    private float _wallMark;
    private int _lightColor;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "SHOCKWAVE":
                var fields = value.Split(',', StringSplitOptions.TrimEntries);
                _range = FieldFloat(fields, 0);
                _force = FieldFloat(fields, 1);
                _shockDamage = FieldInt(fields, 2);
                _shockType = fields.Length > 3 ? (DamageType)KeyFlags.Parse(fields[3], DamageTypes.Names) : DamageType.None;
                return true;
            case "SHOCKWAVE_RANGE":
                _range = ObjectPlacement.ParseFloat(value);
                return true;
            case "SHOCKWAVE_FORCE":
                _force = ObjectPlacement.ParseFloat(value);
                return true;
            case "SHOCKWAVE_DAMAGE":
                _shockDamage = KeyFlags.Number(value);
                return true;
            case "SHOCKWAVE_DAMAGETYPE":
                _shockType = (DamageType)KeyFlags.Parse(value, DamageTypes.Names);
                return true;
            case "CAMERASHAKE":
                var shake = value.Split(',', StringSplitOptions.TrimEntries);
                _shake = new CameraShakeInfo(FieldFloat(shake, 0), FieldFloat(shake, 1), FieldFloat(shake, 2), FieldFloat(shake, 3));
                return true;
            case "CAMERASHAKE_RANGE":
                _shake = _shake with { Range = ObjectPlacement.ParseFloat(value) };
                return true;
            case "CAMERASHAKE_FORCE":
            case "CAMERASHAKE_STRENGTH":
                _shake = _shake with { Strength = ObjectPlacement.ParseFloat(value) };
                return true;
            case "CAMERASHAKE_DURATION":
                _shake = _shake with { Duration = ObjectPlacement.ParseFloat(value) };
                return true;
            case "CAMERASHAKE_SPEED":
                _shake = _shake with { Speed = ObjectPlacement.ParseFloat(value) };
                return true;
            case "RADIUS":
                _radius = ObjectPlacement.ParseFloat(value);
                return true;
            case "WALLMARK":
                _wallMark = ObjectPlacement.ParseFloat(value);
                return true;
            case "LIGHTCOLOR":
                _lightColor = KeyFlags.Number(value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        var center = World.WorldMatrix(Index).Translation;
        if (_range > 0 && (_shockDamage != 0 || _force != 0))
        {
            EffectArea.SendRadius(World, new RadiusDamageInfo(center, _shockDamage, _shockType, (int)_range, (int)_force),
                Owner, World.Reference(Index), Passport?.Exclude0 ?? ObjectReference.None, Passport?.Exclude1 ?? ObjectReference.None);
        }

        if (_shake.Range > 0)
        {
            EffectArea.SendShake(World, center, _shake);
        }
    }

    // GC:100DABE0 over COLORS0…2: RADIUS as a whole number, WALLMARK's float bits, ~LIGHTCOLOR
    // (Р15 part 5.7, rows 2–3: repeated, nothing reads them).
    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        Core.SetData(ExtModelWords.Colors, unchecked((int)(long)_radius));
        Core.SetData(ExtModelWords.Colors + 1, BitConverter.SingleToInt32Bits(_wallMark));
        Core.SetData(ExtModelWords.Colors + 2, ~_lightColor);
    }

    private static float FieldFloat(string[] fields, int index) =>
        index < fields.Length ? ObjectPlacement.ParseFloat(fields[index]) : 0;

    private static int FieldInt(string[] fields, int index) => index < fields.Length ? KeyFlags.Number(fields[index]) : 0;
}

/// <summary>A five-entry repeating damage zone; <c>FireWall</c> uses the same server behaviour.</summary>
public class PainBoxObject : DamageObject
{
    private readonly Victim[] _victims = new Victim[5];

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_victims.Length);
        foreach (var victim in _victims) { writer.Write(victim.Reference.Index); writer.Write(victim.Reference.Generation); writer.Write(victim.NextTick); }
    }

    public PainBoxObject() => IntersectNotify = CollisionFlags.Character;

    public int VictimCount => _victims.Count(victim => World.Resolve(victim.Reference) >= 0);

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code != PhysicsMessages.Intersection || message.Param0 == Index || DamageInterval <= 0
            || World[message.Param0] is not CharacterObject)
        {
            return base.OnMessage(message);
        }

        var target = message.Param0;
        var slot = Array.FindIndex(_victims, victim => World.Resolve(victim.Reference) == target);
        if (slot >= 0 && World.Tick < _victims[slot].NextTick)
        {
            return 1;
        }

        if (slot < 0)
        {
            slot = Array.FindIndex(_victims, victim => World.Resolve(victim.Reference) < 0);
            if (slot < 0)
            {
                slot = Array.IndexOf(_victims, _victims.MinBy(victim => victim.NextTick));
            }
        }

        World.Send(target, new ObjectMessage(GameMessages.Damage, Sender: Owner >= 0 ? Owner : Index, Data: Damage));
        _victims[slot] = new Victim(World.Reference(target), World.Tick + DamageInterval);
        return 1;
    }

    private readonly record struct Victim(ObjectReference Reference, int NextTick);
}

/// <summary>
/// A <see cref="PainBoxObject"/> whose fire seed is randomized when ANIMATTR1 is one (GC:100E69A0:
/// ANIMATTR1 = (float)rand(), still a float the fire reads as a whole number).
/// </summary>
public sealed class FireWallObject : PainBoxObject
{
    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (ExtModelWords.AnimationAttribute(Core, 1) == 1)
        {
            Core.SetData(ExtModelWords.AnimationAttributes + 1, BitConverter.SingleToInt32Bits(World.Random(32768)));
        }
    }
}

/// <summary>A growing staff wave: force every tick, damage exactly once per configured interval.</summary>
public sealed class StaffShockwaveObject : DamageObject
{
    private float _maximumRadius;
    private float _growth;
    private float _force;
    private string? _expandSound;
    private CameraShakeInfo _shake;
    private int _damageCountdown;

    public float CurrentRadius { get; private set; }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "RADIUS":
                _maximumRadius = ObjectPlacement.ParseFloat(value);
                return true;
            case "RADIUSGROWTH":
                _growth = ObjectPlacement.ParseFloat(value);
                return true;
            case "FORCE":
                _force = ObjectPlacement.ParseFloat(value);
                return true;
            case "SOUND_EXPAND":
                _expandSound = value;
                return true;
            case "CAMERASHAKE":
                var fields = value.Split(',', StringSplitOptions.TrimEntries);
                _shake = new CameraShakeInfo(Float(fields, 0), Float(fields, 1), Float(fields, 2), Float(fields, 3));
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        var center = World.WorldMatrix(Index).Translation;
        World.PlaySound(center, World.SoundNumber(_expandSound));
        if (_shake.Range > 0)
        {
            EffectArea.SendShake(World, center, _shake);
        }
    }

    protected override void OnRefresh()
    {
        base.OnRefresh();
        if (IsDestroyed || _maximumRadius <= 0)
        {
            return;
        }

        // GC:100D73A0: без положительного RADIUSGROWTH волна сразу имеет полный радиус.
        CurrentRadius = _growth <= 0 ? _maximumRadius : MathF.Min(_maximumRadius, CurrentRadius + (_growth / TickTime.PerSecond));
        // GC:100D73A0: the countdown starts at 0 (100D6EF0), so the first refresh already damages,
        // at the first step of the radius. The original reloads it with the interval and only counts
        // down on the other ticks - a period of interval + 1, fixed to the interval (R15 no. 4).
        // Phase matters for growing waves: quakestrike (600/s, 1 s, 0.5 s) hits at radius 30 and 330,
        // never at its full 600.
        var amount = 0;
        if (_damageCountdown <= 0) { amount = Damage.Amount; _damageCountdown = DamageInterval; }
        _damageCountdown--;
        var wave = new RadiusDamageInfo(World.WorldMatrix(Index).Translation, amount, Damage.Type,
            (int)CurrentRadius, (int)_force);
        EffectArea.SendRadius(World, wave, Owner, World.Reference(Owner));
    }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_damageCountdown);
        writer.Write(CurrentRadius);
    }

    private static float Float(string[] fields, int index) =>
        index < fields.Length ? ObjectPlacement.ParseFloat(fields[index]) : 0;
}

/// <summary>An explosion that releases a uniformly chosen number of characters after a delay.</summary>
public sealed class ExplosionSpawnObject : ExplosionObject
{
    private readonly List<ObjectReference> _spawned = [];
    private string? _spawn;
    private int _minimum = 1;
    private int _maximum = 1;
    private float _minimumSpeed;
    private float _maximumSpeed;
    private int _spawnDelay;
    private int _resetDelay;
    private bool _didSpawn;
    private bool _didReset;

    public IReadOnlyList<ObjectReference> Spawned => _spawned;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_spawned.Count);
        foreach (var spawned in _spawned) { writer.Write(spawned.Index); writer.Write(spawned.Generation); }
        writer.Write(_didSpawn); writer.Write(_didReset);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "SPAWN":
                _spawn = value;
                return true;
            case "MINSPAWN":
                _minimum = KeyFlags.Number(value);
                return true;
            case "MAXSPAWN":
                _maximum = KeyFlags.Number(value);
                return true;
            case "MINSPEED":
                _minimumSpeed = ObjectPlacement.ParseFloat(value);
                return true;
            case "MAXSPEED":
                _maximumSpeed = ObjectPlacement.ParseFloat(value);
                return true;
            case "SPAWNDELAY":
                _spawnDelay = KeyFlags.Ticks(value);
                return true;
            case "RESETCHARDELAY":
                _resetDelay = KeyFlags.Ticks(value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    // GC:100D7CA0: the reset first, the lifetime (base, 100DA7F0) at the end; a Ghost answer
    // of 0 means the gnome never went solid (a wall or another gnome holds its spot), and the
    // spawner telefrags it from itself instead of leaving a bodyless ghost until the map ends.
    protected override void OnRefresh()
    {
        if (IsDestroyed)
        {
            return;
        }

        var age = World.Tick - Core.AnimationTick;
        if (!_didSpawn && age >= _spawnDelay)
        {
            _didSpawn = true;
            SpawnCharacters();
        }

        if (_didSpawn && !_didReset && age >= _spawnDelay + _resetDelay)
        {
            _didReset = true;
            foreach (var reference in _spawned)
            {
                var character = World.Resolve(reference);
                if (character >= 0)
                {
                    World.Send(character, new ObjectMessage(GameMessages.Immortal, 0, Sender: Index));
                    if (World.Send(character, new ObjectMessage(GameMessages.Ghost, 0, Sender: Index)) == 0)
                    {
                        World.Send(character, new ObjectMessage(GameMessages.Telefrag, 0, 0, Index));
                    }
                }
            }
        }

        base.OnRefresh();
    }

    private void SpawnCharacters()
    {
        if (string.IsNullOrEmpty(_spawn))
        {
            return;
        }

        var min = Math.Min(_minimum, _maximum);
        var max = Math.Max(_minimum, _maximum);
        var count = min + World.Random(Math.Max(0, max - min) + 1);
        var center = World.WorldMatrix(Index).Translation;
        for (var i = 0; i < count; i++)
        {
            var direction = new Vector3((float)(2 * World.RandomFraction() - 1),
                (float)(2 * World.RandomFraction() - 1), (float)World.RandomFraction());
            direction = direction.LengthSquared() > 0 ? Vector3.Normalize(direction) : Vector3.UnitZ;
            var speed = _minimumSpeed + ((float)World.RandomFraction() * Math.Max(0, _maximumSpeed - _minimumSpeed));
            var velocity = direction * speed;
            var character = World.Create(_spawn, Matrix4x4.CreateTranslation(center + velocity), Index);
            if (character < 0)
            {
                continue;
            }

            _spawned.Add(World.Reference(character));
            World.Physics.SetVelocity(character, velocity);
            World.Send(character, new ObjectMessage(GameMessages.Immortal, 1, Sender: Index));
            World.Send(character, new ObjectMessage(GameMessages.Ghost, 1, Sender: Index));
        }
    }
}

/// <summary>
/// A model left in a hit skeleton node which can periodically damage its carrier (GC:100E1C90 →
/// 100DCA70): it becomes the carrier's child; on a node other than 0 the node goes to m_Data[7] and
/// the local matrix is the one relative to the node, which the client multiplies by the node of the
/// carrier's pose (<see cref="NodeAttachment"/>); on node 0 it is an ordinary child.
/// </summary>
public class AttachModelObject : DamageObject
{
    private int _attachType;
    private bool _attachedOnly;
    private ObjectReference _carrier = ObjectReference.None;
    private int _nextDamage;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_carrier.Index); writer.Write(_carrier.Generation); writer.Write(_nextDamage);
    }

    public int AttachedNode { get; private set; } = -1;

    public Matrix4x4 LocalToNode { get; private set; } = Matrix4x4.Identity;

    public int Carrier => World.Resolve(_carrier);

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "ATTACHTYPE":
                _attachType = node.Value.Trim().ToLowerInvariant() switch
                {
                    "painfull" or "painful" => 1,
                    "leathal" or "lethal" => 2,
                    _ => 0,
                };
                return true;
            case "ALLOWATTACHEDONLY":
                _attachedOnly = KeyFlags.Number(node.Value) != 0 || node.Value.Length == 0;
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        if (Passport?.Collision is not { IsHit: true, Object: >= 0 } hit || World[hit.Object] is not CharacterObject)
        {
            if (_attachedOnly)
            {
                World.Destroy(Index);
            }

            return;
        }

        var request = new AttachModelRequest(hit.Node, hit.HitCode, _attachType);
        if (World.Send(hit.Object, new ObjectMessage(GameMessages.AttachModel, Sender: Index, Data: request)) == 0)
        {
            World.Destroy(Index);
            return;
        }

        _carrier = World.Reference(hit.Object);
        AttachedNode = hit.Node;
        LocalToNode = World.WorldMatrix(Index) * hit.NodeInverse;
        _nextDamage = World.Tick + DamageInterval;
        NodeAttachments.Attach(World, Index, hit.Object, hit.Node, LocalToNode);
    }

    protected override void OnRefresh()
    {
        base.OnRefresh();
        var carrier = Carrier;
        if (IsDestroyed || carrier < 0)
        {
            return;
        }

        if (DamageInterval > 0 && World.Tick >= _nextDamage)
        {
            World.Send(carrier, new ObjectMessage(GameMessages.Damage, Sender: Owner, Data: Damage));
            _nextDamage += DamageInterval;
        }
    }
}

/// <summary>An attach-model shield with an ellipsoid radius and cancellable delayed destruction.</summary>
public sealed class StaffShieldObject : AttachModelObject
{
    private int _fadeTick = -1;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_fadeTick);
    }

    public Vector3 Radius { get; private set; }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "RADIUS")
        {
            Radius = ObjectPlacement.ParseVector(node.Value);
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        Core.Flags |= ExtModelObjectFlags.StaffShieldGlow;
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code != GameMessages.StaffShield)
        {
            return base.OnMessage(message);
        }

        // Decisions.md 58: the shield glows while it is up, not while it fades.
        Core.Flags = message.Param0 switch
        {
            0 => Core.Flags & ~ExtModelObjectFlags.StaffShieldGlow,
            1 => Core.Flags | ExtModelObjectFlags.StaffShieldGlow,
            _ => Core.Flags,
        };
        switch (message.Param0)
        {
            case 0:
                _fadeTick = World.Tick + DestroyDelayTicks;
                if (DestroyDelayTicks == 0)
                {
                    World.Destroy(Index);
                }

                break;
            case 1:
                _fadeTick = -1;
                break;
            case 2:
                Core.AnimationTick = World.Tick;
                break;
        }

        return 1;
    }

    protected override void OnRefresh()
    {
        base.OnRefresh();
        if (!IsDestroyed && _fadeTick >= 0 && World.Tick >= _fadeTick)
        {
            World.Destroy(Index);
        }
    }
}

/// <summary>
/// Hangs an object on its carrier as the original does (GC:100DCA70, 100E36C0): the attached flag,
/// the child of the carrier, and on a node other than 0 the node in m_Data[7] with the local matrix
/// relative to the node. The server's own world matrix is then local · the carrier's matrix, as the
/// original's engine composes it; only the client draws it on the node (<see cref="NodeAttachment"/>).
/// </summary>
internal static class NodeAttachments
{
    public static void Attach(ServerWorld world, int index, int carrier, int node, in Matrix4x4 localToNode)
    {
        if (world[index] is not { } obj)
        {
            return;
        }

        // A node without a matrix (no pose answered the hit) hangs it on the carrier as on node 0.
        node = node > 0 && localToNode.GetDeterminant() != 0 ? node : 0;
        obj.Core.Flags |= ExtModelObjectFlags.Attached;
        obj.Core.Data7 = node;
        world.SetParent(index, carrier);
        if (node > 0 && obj.Core.Parent == carrier)
        {
            world.Physics.Place(index, localToNode);
        }
    }
}

/// <summary>Selection, line-of-sight and attenuation shared by radius-damage receivers.</summary>
internal static class EffectArea
{
    private const CollisionFlags RadiusObjects = (CollisionFlags)0x404;
    private const CollisionFlags WaveTrace = (CollisionFlags)0x426;
    private const MediumFlags WaveSolid = MediumFlags.Solid | MediumFlags.PhysSolid;

    public static void SendRadius(ServerWorld world, in RadiusDamageInfo damage, int sender, params ObjectReference[] excluded)
    {
        if (damage.Radius <= 0)
        {
            return;
        }

        var extent = new Vector3(damage.Radius);
        var selection = world.Physics.PushEmptySelection();
        List<int> targets;
        try
        {
            world.Physics.SelectBox(selection, new Box3(damage.Center - extent, damage.Center + extent), RadiusObjects);
            foreach (var reference in excluded)
            {
                world.Physics.Deselect(selection, world.Resolve(reference));
            }

            targets = [.. world.Physics.GetSelection(selection)];
        }
        finally
        {
            world.Physics.PopSelection();
        }

        foreach (var target in targets)
        {
            world.Send(target, new ObjectMessage(GameMessages.RadiusDamage, Sender: sender, Data: damage));
        }
    }

    public static DamageInfo? Damage(ServerWorld world, int target, in RadiusDamageInfo damage, int sender)
    {
        var bounds = world.Physics.Bounds(target);
        var center = (bounds.Min + bounds.Max) * 0.5f;
        var half = (bounds.Max - bounds.Min) * 0.5f;
        var delta = center - damage.Center;
        var horizontal = MathF.Max(0, new Vector2(delta.X, delta.Y).Length() - MathF.Min(half.X, half.Y));
        var vertical = MathF.Max(0, MathF.Abs(delta.Z) - half.Z);
        var distance = MathF.Sqrt((horizontal * horizontal) + (vertical * vertical));
        if (damage.Radius <= 0 || distance >= damage.Radius)
        {
            return null;
        }

        var inside = horizontal == 0 && vertical == 0;
        var trace = CollisionInfo.Create();
        if (!inside && world.Physics.IntersectLine(damage.Center, center, CollisionFlags.None, WaveTrace,
                WaveSolid, sender, true, ref trace) && trace.IsHit && trace.Object != target)
        {
            return null;
        }

        var fraction = 1 - (distance / damage.Radius);
        var direction = delta.LengthSquared() > 0 ? Vector3.Normalize(delta) : Vector3.UnitZ;
        var force = direction * (fraction * damage.Force * 0.5f);
        force.Z *= 0.2f;
        return new DamageInfo((ushort)Math.Clamp((int)(damage.Amount * fraction), 0, ushort.MaxValue), damage.Type)
        {
            Point = center,
            Force = force,
            Direction = direction,
        };
    }

    public static void SendShake(ServerWorld world, Vector3 center, in CameraShakeInfo shake)
    {
        IEnumerable<int> targets;
        if (shake.Range <= 256)
        {
            var extent = new Vector3(shake.Range);
            var selection = world.Physics.PushEmptySelection();
            try
            {
                world.Physics.SelectBox(selection, new Box3(center - extent, center + extent), RadiusObjects);
                targets = [.. world.Physics.GetSelection(selection)];
            }
            finally
            {
                world.Physics.PopSelection();
            }
        }
        else
        {
            var rangeSquared = shake.Range * shake.Range;
            targets = world.PlayerObjects.Where(index => index > 0
                && Vector3.DistanceSquared(world.WorldMatrix(index).Translation, center) <= rangeSquared).ToList();
        }

        foreach (var target in targets)
        {
            world.Send(target, new ObjectMessage(GameMessages.CameraShake, Data: shake));
        }
    }
}

internal static class EffectKeys
{
    public static void FloatRange(string value, out float minimum, out float maximum)
    {
        var dash = value.IndexOf('-', 1);
        minimum = ObjectPlacement.ParseFloat(dash < 0 ? value : value[..dash]);
        maximum = dash < 0 ? minimum : ObjectPlacement.ParseFloat(value[(dash + 1)..]);
        if (maximum < minimum)
        {
            (minimum, maximum) = (maximum, minimum);
        }
    }

    public static int RandomTicks(ServerWorld world, string value)
    {
        var dash = value.IndexOf('-', 1);
        if (dash < 0)
        {
            return KeyFlags.Ticks(value);
        }

        var minimum = ObjectPlacement.ParseFloat(value[..dash]);
        var maximum = ObjectPlacement.ParseFloat(value[(dash + 1)..]);
        return (int)((minimum + (world.RandomFraction() * Math.Max(0, maximum - minimum))) * TickTime.PerSecond);
    }

    public static void Damage(string value, out int amount, out DamageType type, out int interval)
    {
        var fields = value.Split(',', StringSplitOptions.TrimEntries);
        amount = fields.Length > 0 ? KeyFlags.Number(fields[0]) : 0;
        type = fields.Length > 1 ? (DamageType)KeyFlags.Parse(fields[1], DamageTypes.Names) : DamageType.None;
        interval = fields.Length > 2 ? KeyFlags.Ticks(fields[2]) : 0;
    }
}
