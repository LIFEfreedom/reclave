using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Animations;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server;

[Flags]
public enum ProjectileFlags
{
    None = 0,
    NoDestroy = 0x1,
    NoAttach = 0x2,
    Bounce = 0x4,
    NoDamageOnImpact = 0x8,
    ExplodeOnTimeout = 0x10,
    KeepLooping = 0x20,
    TrueOffset = 0x40,
}

/// <summary>The common moving, impact, attachment and timeout behaviour of projectile classes.</summary>
public class ProjectileObject : DamageObject
{
    // The class reads the IMPACT contact (OnImpactMessage), so the physics attaches it.
    public override bool WantsImpactData => true;

    private static readonly ImmutableArray<string> ProjectileFlagNames =
        ["NODESTROY", "NOATTACH", "BOUNCE", "NODAMAGEONIMPACT", "EXPLODEONTIMEOUT", "KEEPLOOPING", "TRUEOFFSET"];

    private float _minimumVelocity;
    private float _maximumVelocity;
    private Vector3 _rotationVelocity;
    private float _impactForce;
    private float _maxRenderOffsetBlendTime = 1.5f;
    private string? _timeoutEffect;
    private float _timeoutOffset;
    private float _timeoutVelocityFactor;
    private string? _attachClass;
    private string? _attachClassWorld;
    private string? _attachClassCharacter;
    private bool _attachAligned;
    private int _attachAxis;
    private CollisionFlags _attachObjects;
    private CollisionFlags _collisionObjects = (CollisionFlags)0x27;
    private string? _explosion;
    private int _explosionType;
    private int _explosionAxis;
    private ProjectileFlags _flags;
    private int _removeModels;
    private int _shockRadius;
    private int _shockForce;
    private int _shockDamage;
    private DamageType _shockType;
    private string? _soundHit;
    private string? _soundHitWorld;
    private string? _soundHitCharacter;
    private int _destroyAt = -1;
    private bool _timedOut;
    private bool _physicalImpactHandled;

    public bool IsStopped => (Core.Flags & ProjectileObjectFlags.Stopped) != 0;

    public bool IsAttached => (Core.Flags & ProjectileObjectFlags.Attached) != 0;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write((int)_flags); writer.Write(_destroyAt);
        writer.Write(_timedOut); writer.Write(_physicalImpactHandled);
    }

    protected CollisionFlags CollisionObjects => _collisionObjects;

    protected ProjectileFlags Flags => _flags;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "VELOCITY":
                EffectKeys.FloatRange(value, out _minimumVelocity, out _maximumVelocity);
                return true;
            case "ROTVELOCITY":
                _rotationVelocity = ObjectPlacement.ParseVector(value);
                return true;
            case "MAXRENDEROFFSETBLENDTIME":
                _maxRenderOffsetBlendTime = ObjectPlacement.ParseFloat(value);
                return true;
            case "IMPACTFORCE":
                _impactForce = ObjectPlacement.ParseFloat(value);
                return true;
            case "TIMEOUT_EFFECT":
                ParseTimeout(value);
                return true;
            case "ATTACHCLASS":
                _attachClass = value;
                return true;
            case "ATTACHCLASSWORLD":
                _attachClassWorld = value;
                return true;
            case "ATTACHCLASSCHAR":
                _attachClassCharacter = value;
                return true;
            case "ATTACHALIGNED":
                _attachAligned = KeyFlags.Number(value) != 0 || value.Length == 0;
                return true;
            case "ATTACHALIGNEDAXIS":
                _attachAxis = KeyFlags.Number(value);
                return true;
            case "ATTACHONOBJECTS":
                _attachObjects = ParseObjectMask(value);
                return true;
            case "COLLISIONOBJECTS":
                _collisionObjects = ParseObjectMask(value);
                if (_collisionObjects == CollisionFlags.None)
                {
                    _collisionObjects = (CollisionFlags)0x27;
                }

                return true;
            case "EXPLOSION":
                _explosion = value;
                return true;
            case "EXPLOSIONUW":
                return true;
            case "EXPLOSIONTYPE":
                _explosionType = value.Equals("aligned", StringComparison.OrdinalIgnoreCase) ? 1
                    : value.Equals("reflected", StringComparison.OrdinalIgnoreCase) ? 0 : KeyFlags.Number(value);
                return true;
            case "EXPLOSIONALIGNAXIS":
                _explosionAxis = KeyFlags.Number(value);
                return true;
            case "FLAGS":
                _flags = (ProjectileFlags)KeyFlags.Parse(value, ProjectileFlagNames);
                return true;
            case "REMOVEATTACHEDMODEL":
                _removeModels = ParseModels(value);
                return true;
            case "SHOCKWAVE":
                ParseShockwave(value);
                return true;
            case "SOUND_HIT":
                _soundHit = value;
                return true;
            case "SOUND_HITWORLD":
                _soundHitWorld = value;
                return true;
            case "SOUND_HITCHAR":
                _soundHitCharacter = value;
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        var fraction = Passport?.Fraction ?? 1;
        var speed = Passport?.SpeedMode switch
        {
            1 => fraction,
            2 => _minimumVelocity + ((_maximumVelocity - _minimumVelocity) * fraction),
            _ => _minimumVelocity + ((float)World.RandomFraction() * Math.Max(0, _maximumVelocity - _minimumVelocity)),
        };
        var matrix = World.WorldMatrix(Index);
        if (Passport?.Weapon is { } aimWeapon && aimWeapon.Flags.HasFlag(RpgItemFlags.AutoAim)
            && World[ServerWorld.GameObjectIndex] is GameObject { AutoAimEnabled: true }
            && World[Owner] is CharacterObject aiming && World.PlayerOfObject(Owner) is { Client: >= 0 })
        {
            matrix = aiming.ProjectileAimMatrix(Damage.Type);
            World.Physics.Place(Index, matrix);
        }

        Core.Data6 = PackOffset(Vector3.Zero);
        var trueOffset = (_flags & ProjectileFlags.TrueOffset) != 0;
        if ((Passport?.MuzzleWeapon ?? Passport?.Weapon) is { } weapon
            && World[Owner] is CharacterObject character
            && character.MuzzlePosition(weapon, trueOffset ? 0.1f : 0) is { } muzzle)
        {
            if (trueOffset)
            {
                World.Physics.PlaceAt(Index, muzzle);
            }
            else
            {
                var blend = speed > 0 ? MathF.Min(_maxRenderOffsetBlendTime, 24 / speed) : 0;
                Core.Data6 = PackOffset(muzzle - matrix.Translation) | ((byte)(blend * 8) << 24);
            }
        }

        // Decisions.md 58: a staff's shot glows on the client.
        if (Passport?.MuzzleWeapon?.ClassName.ToLowerInvariant() is "stafffire" or "staffsummon")
        {
            Core.Flags |= ProjectileObjectFlags.StaffGlow;
        }

        var forward = Vector3.Normalize(new Vector3(matrix.M11, matrix.M12, matrix.M13));
        World.Physics.SetVelocity(Index, forward * speed);
        if (_rotationVelocity != Vector3.Zero)
        {
            // 100E3230: три угла за тик, Z → Y → X, затем кватернион → ось/обороты (10064950).
            var rotation = Matrix4x4.Identity;
            EngineAngles.TurnZ(ref rotation, _rotationVelocity.Z);
            EngineAngles.TurnY(ref rotation, _rotationVelocity.Y);
            EngineAngles.TurnX(ref rotation, _rotationVelocity.X);
            var quaternion = EngineRotation.FromMatrix(rotation);
            var axis = new Vector3(quaternion.X, quaternion.Y, quaternion.Z);
            var lengthSquared = axis.LengthSquared();
            World.Physics.SetRotationVelocity(Index,
                lengthSquared <= 0.000001f ? Vector3.UnitX : axis / MathF.Sqrt(lengthSquared),
                lengthSquared <= 0.000001f ? 0 : MathF.Acos(Math.Clamp(quaternion.W, -1, 1)) / MathF.PI);
        }

        Core.Flags |= ObjectFlags.SendVelocity | ObjectFlags.SendRotation;
    }

    protected override void OnRefresh()
    {
        base.OnRefresh();
        if (IsDestroyed)
        {
            return;
        }

        if (_destroyAt >= 0)
        {
            if (World.Tick >= _destroyAt)
            {
                World.Destroy(Index);
            }

            return;
        }

        if (IsStopped)
        {
            return;
        }

        BeforeMove();
        if (IsDestroyed || IsStopped)
        {
            return;
        }

        MoveProjectile();
    }

    protected virtual void BeforeMove()
    {
    }

    protected virtual void MoveProjectile()
    {
        if (Core.Physics.Primitive != PrimitiveType.None)
        {
            var move = new MoveParameters();
            World.Physics.Move(Index, 1, ref move);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == PhysicsMessages.Impact && message.Data is CollisionInfo hit)
        {
            return OnImpactMessage(hit);
        }

        return base.OnMessage(message);
    }

    protected override void OnLifetimeEnded() => Timeout();

    protected virtual int OnImpactMessage(in CollisionInfo hit)
    {
        // 100E36C0: повторный физический удар ничего не делает, даже с NOATTACH.
        if (_physicalImpactHandled)
        {
            return 0;
        }

        _physicalImpactHandled = true;
        if (_flags.HasFlag(ProjectileFlags.NoDestroy))
        {
            if (_flags.HasFlag(ProjectileFlags.NoAttach))
            {
                return 0;
            }

            if (((World[hit.Object]?.Core.Collision ?? CollisionFlags.None) & CollisionFlags.Player) != 0)
            {
                World.Destroy(Index);
                return 2;
            }

            World.Physics.PlaceAt(Index, hit.Point + hit.Plane.Normal);
            Stop();
            AttachModels();
            // 100E36C0: the child of what it hit, on the hit's skeleton node when there is one.
            if (World[hit.Object] is { } target && (target.Core.Collision & CollisionFlags.World) == 0)
            {
                NodeAttachments.Attach(World, Index, hit.Object, hit.Node, World.WorldMatrix(Index) * hit.NodeInverse);
            }

            return 2;
        }

        Explode(hit);
        Finish();
        return 2;
    }

    protected virtual int OnTraceImpact(in CollisionInfo hit)
    {
        Impact(hit);
        return 2;
    }

    protected virtual void Impact(in CollisionInfo hit)
    {
        var character = ((World[hit.Object]?.Core.Collision ?? CollisionFlags.None) & CollisionFlags.Character) != 0;
        PlayHitSound(hit);
        CreateAttachment(hit, character);
        if (!_flags.HasFlag(ProjectileFlags.NoAttach))
        {
            AttachModels();
        }

        if (_flags.HasFlag(ProjectileFlags.NoDestroy))
        {
            SendImpactDamage(hit);
            Stop();
            return;
        }

        Explode(hit);
        Finish();
    }

    private void SendImpactDamage(in CollisionInfo hit)
    {
        var matrix = World.WorldMatrix(Index);
        // Р15, строка 21: NODAMAGEONIMPACT читается, но оригинал не проверяет этот бит.
        if (hit.Object >= 0 && Damage.Amount > 0)
        {
            var damage = Damage with
            {
                Location = hit.HitCode,
                Point = hit.Point,
                Force = new Vector3(matrix.M11, matrix.M12, matrix.M13) * _impactForce,
                Direction = hit.Plane.Normal,
                Effect = DamageEffect,
                Collision = hit,
            };
            World.Send(hit.Object, new ObjectMessage(GameMessages.Damage, Sender: Owner, Data: damage));
        }
    }

    protected virtual void Explode(CollisionInfo? hit)
    {
        var point = hit?.Point ?? World.WorldMatrix(Index).Translation;
        if (!string.IsNullOrEmpty(_explosion))
        {
            World.Create(_explosion, ExplosionMatrix(hit, point), Owner);
        }

        if (hit is { } collision)
        {
            SendImpactDamage(collision);
        }

        if (_shockRadius > 0 && (_shockDamage != 0 || _shockForce != 0))
        {
            EffectArea.SendRadius(World, new RadiusDamageInfo(point, _shockDamage, _shockType, _shockRadius, _shockForce),
                Owner, World.Reference(Index));
        }
    }

    private Matrix4x4 ExplosionMatrix(CollisionInfo? hit, Vector3 point)
    {
        // 100DFB60/100DE040: без попадания — единичная ориентация; отступ модели не смещает волну.
        if (hit is not { IsHit: true } collision)
        {
            return Matrix4x4.CreateTranslation(point);
        }

        var normal = collision.Plane.Normal;
        Vector3 x, y, z;
        if (_explosionType == 1)
        {
            switch (_explosionAxis)
            {
                case 1:
                    y = NormalizedOrZero(normal);
                    x = MathF.Abs(normal.X) >= 0.95f ? Vector3.UnitZ : Vector3.UnitX;
                    z = NormalizedOrZero(Vector3.Cross(x, y));
                    x = Vector3.Cross(y, z);
                    break;
                case 2:
                    z = NormalizedOrZero(normal);
                    x = MathF.Abs(normal.Z) >= 0.95f ? Vector3.UnitY : Vector3.UnitX;
                    y = NormalizedOrZero(Vector3.Cross(z, x));
                    x = Vector3.Cross(y, z);
                    break;
                default:
                    x = NormalizedOrZero(normal);
                    y = MathF.Abs(normal.Y) >= 0.95f ? Vector3.UnitX : new Vector3(0, 1, 1);
                    z = NormalizedOrZero(Vector3.Cross(x, y));
                    y = Vector3.Cross(z, x);
                    break;
            }

            point = collision.Point + normal * 5;
        }
        else
        {
            var matrix = World.WorldMatrix(Index);
            x = NormalizedOrZero(Vector3.Reflect(new Vector3(matrix.M11, matrix.M12, matrix.M13), normal));
            y = NormalizedOrZero(Vector3.Cross(Vector3.UnitZ, x));
            z = Vector3.Cross(x, y);
            point = collision.Point + normal;
        }

        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0,
            point.X, point.Y, point.Z, 1);
    }

    protected static Vector3 NormalizedOrZero(Vector3 value) =>
        value.LengthSquared() > 0 ? Vector3.Normalize(value) : Vector3.Zero;

    protected void Finish()
    {
        Stop();
        if (DestroyDelayTicks > 0)
        {
            _destroyAt = World.Tick + DestroyDelayTicks;
        }
        else
        {
            World.Destroy(Index);
        }
    }

    protected void Stop()
    {
        Core.Flags |= ProjectileObjectFlags.Stopped;
        World.Physics.SetVelocity(Index, Vector3.Zero);
        World.Physics.SetRotationVelocity(Index, Vector3.Zero, 0);
        World.Physics.SetPhysics(Index, PhysicsState.Default);
        if (!_flags.HasFlag(ProjectileFlags.KeepLooping))
        {
            Core.Sound0 = Core.Sound1 = 0;
        }
    }

    private void Timeout()
    {
        if (_timedOut)
        {
            return;
        }

        _timedOut = true;
        if (!string.IsNullOrEmpty(_timeoutEffect))
        {
            var matrix = World.WorldMatrix(Index);
            if (_timeoutOffset > 0)
            {
                matrix.Translation += Core.Velocity * _timeoutOffset;
            }

            var effect = World.Create(_timeoutEffect, matrix, Owner, data: Passport);
            if (effect >= 0 && _timeoutVelocityFactor > 0)
            {
                World.Physics.SetVelocity(effect, Core.Velocity * _timeoutVelocityFactor);
            }
        }

        if (_flags.HasFlag(ProjectileFlags.ExplodeOnTimeout))
        {
            Explode(null);
        }

        Finish();
    }

    private void AttachModels()
    {
        Core.Flags |= ProjectileObjectFlags.Attached;
        for (var slot = 0; slot < 3; slot++)
        {
            if ((_removeModels & (1 << slot)) != 0)
            {
                Core.SetModel(slot, 0);
            }
        }
    }

    protected void CreateAttachment(in CollisionInfo hit, bool character)
    {
        if (World[hit.Object] is not { } target
            || _attachObjects != CollisionFlags.None && (target.Core.Collision & _attachObjects) == 0)
        {
            return;
        }

        var template = character ? _attachClassCharacter ?? _attachClass :
            (target.Core.Collision & CollisionFlags.World) != 0 ? _attachClassWorld ?? _attachClass : _attachClass;
        if (string.IsNullOrEmpty(template))
        {
            return;
        }

        var matrix = _attachAligned ? Aligned(hit.Point, hit.Plane.Normal, _attachAxis) : World.WorldMatrix(Index);
        var passport = (Passport ?? new EffectPassport()) with { Collision = hit };
        World.Create(template, matrix, Owner, data: passport);
    }

    protected void PlayHitSound(in CollisionInfo hit, bool scaleByImpact = true)
    {
        // 100DB9E0: общий звук и звук категории складываются; используется ненормализованная скорость за тик.
        var incidence = -Vector3.Dot(hit.Plane.Normal, Core.Velocity);
        if (scaleByImpact && incidence <= 0.1f)
        {
            return;
        }

        var volume = scaleByImpact ? Math.Clamp((incidence - 0.1f) / 0.9f, 0, 1) : 1;
        var character = ((World[hit.Object]?.Core.Collision ?? CollisionFlags.None) & CollisionFlags.Character) != 0;
        World.PlaySound(hit.Point, World.SoundNumber(_soundHit), volume: volume);
        World.PlaySound(hit.Point, World.SoundNumber(character ? _soundHitCharacter : _soundHitWorld), volume: volume);
    }

    private void ParseTimeout(string value)
    {
        var fields = value.Split(',', StringSplitOptions.TrimEntries);
        _timeoutEffect = fields.ElementAtOrDefault(0);
        _timeoutOffset = fields.Length > 1 ? ObjectPlacement.ParseFloat(fields[1]) : 0;
        _timeoutVelocityFactor = fields.Length > 2 ? ObjectPlacement.ParseFloat(fields[2]) : 0;
    }

    private void ParseShockwave(string value)
    {
        var fields = value.Split(',', StringSplitOptions.TrimEntries);
        _shockRadius = fields.Length > 0 ? KeyFlags.Number(fields[0]) : 0;
        _shockForce = fields.Length > 1 ? KeyFlags.Number(fields[1]) : 0;
        _shockDamage = fields.Length > 2 ? KeyFlags.Number(fields[2]) : 0;
        _shockType = fields.Length > 3 ? (DamageType)KeyFlags.Parse(fields[3], DamageTypes.Names) : DamageType.None;
    }

    // Ключи снарядов называют группы объектов, а не биты PHYSPRIM: world включает три бита.
    protected static CollisionFlags ParseObjectMask(string value, bool allWins = false)
    {
        var result = (CollisionFlags)KeyFlags.Parse(value, PhysicsKeyFlags.Collision);
        var excludeCharacters = false;
        var all = false;
        foreach (var token in value.Split([' ', ',', '+'], StringSplitOptions.RemoveEmptyEntries))
        {
            switch (token.ToUpperInvariant())
            {
                case "CHARACTERS": result |= CollisionFlags.Character; break;
                case "TRIGGERS": result |= CollisionFlags.Trigger; break;
                case "WORLD": result |= (CollisionFlags)0x7; break;
                case "ALL": result |= (CollisionFlags)ushort.MaxValue; all = true; break;
                case "NOTCHARACTERS": excludeCharacters = true; break;
            }
        }

        return excludeCharacters && !(allWins && all) ? result & ~CollisionFlags.Character : result;
    }

    private static int ParseModels(string value)
    {
        var result = 0;
        foreach (var field in value.Split([',', '+', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (field.StartsWith("MODEL", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(field.AsSpan(5), out var slot) && slot is >= 0 and < 3)
            {
                result |= 1 << slot;
            }
        }

        return result;
    }

    private static int PackOffset(Vector3 value)
    {
        var x = (byte)(((value.X / 254f) + 0.5f) * 128);
        var y = (byte)(((value.Y / 254f) + 0.5f) * 128);
        var z = (byte)(((value.Z / 254f) + 0.5f) * 128);
        return (x << 16) | (y << 8) | z;
    }

    protected static Matrix4x4 Aligned(Vector3 point, Vector3 normal, int axis)
    {
        var aligned = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitX;
        var helper = MathF.Abs(Vector3.Dot(aligned, Vector3.UnitZ)) < 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        var side = Vector3.Normalize(Vector3.Cross(helper, aligned));
        var third = Vector3.Cross(aligned, side);
        var axes = new[] { aligned, side, third };
        if (axis is >= 0 and < 3 && axis != 0)
        {
            (axes[0], axes[axis]) = (axes[axis], axes[0]);
        }

        return new Matrix4x4(axes[0].X, axes[0].Y, axes[0].Z, 0,
            axes[1].X, axes[1].Y, axes[1].Z, 0, axes[2].X, axes[2].Y, axes[2].Z, 0,
            point.X, point.Y, point.Z, 1);
    }
}

/// <summary>A projectile without a primitive which traces one velocity-long segment per tick.</summary>
public class TracerObject : ProjectileObject
{
    protected override void MoveProjectile()
    {
        if (Core.Physics.Primitive != PrimitiveType.None)
        {
            base.MoveProjectile();
            return;
        }

        var from = World.WorldMatrix(Index).Translation;
        var to = from + Core.Velocity;
        if (Core.Flags.HasFlag(ProjectileObjectFlags.InSky))
        {
            var medium = (MediumFlags)World.Physics.GetMedium(to, out _).Flags;
            if (medium.HasFlag(MediumFlags.Sky))
            {
                World.Physics.PlaceAt(Index, to);
                return;
            }

            Core.Flags &= ~ProjectileObjectFlags.InSky;
            var reverseHit = CollisionInfo.Create() with { TraceMode = 2 };
            if ((medium & (MediumFlags.Solid | MediumFlags.PhysSolid)) != 0
                || World.Physics.IntersectLine(to, from, CollisionFlags.Projectile, CollisionObjects,
                    (MediumFlags)0x0B, Owner, true, ref reverseHit) && reverseHit.IsHit
                    && reverseHit.Surface?.Flags.HasFlag(SurfaceFlags.Sky) != true)
            {
                Stop();
                return;
            }

            World.Physics.PlaceAt(Index, to);
            return;
        }

        var hit = CollisionInfo.Create() with { TraceMode = 2 };
        if (World.Physics.IntersectLine(from, to, CollisionFlags.Projectile, CollisionObjects,
                (MediumFlags)0x0B, Owner, true, ref hit) && hit.IsHit)
        {
            World.Physics.PlaceAt(Index, hit.Point);
            if (hit.Surface?.Flags.HasFlag(SurfaceFlags.Sky) == true)
            {
                Core.Flags |= ObjectFlags.LinkInfinite;
                World.Physics.PlaceAt(Index, to);
                if (((MediumFlags)World.Physics.GetMedium(to, out _).Flags & MediumFlags.Sky) != 0)
                {
                    Core.Flags |= ProjectileObjectFlags.InSky;
                }

                return;
            }

            OnTraceImpact(hit);
            return;
        }

        World.Physics.PlaceAt(Index, to);
    }
}

/// <summary>
/// A gravity-driven tracer arrow, aligned to its current velocity and capped at 400 ticks; GRAVITY
/// goes to clients in the core's +376 (PHYS_FRICTION's place, GC:100BC4D0 → 100BC2F0), m_Data[7]
/// being the node of a stuck one.
/// </summary>
public class BurstArrowObject : TracerObject
{
    private float _gravity;

    public BurstArrowObject(float gravity = 0) => _gravity = gravity;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "GRAVITY")
        {
            _gravity = ObjectPlacement.ParseFloat(node.Value);
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        Core.Friction = _gravity;
    }

    protected override void BeforeMove()
    {
        if (World.Tick - Core.AnimationTick > 400)
        {
            Finish();
            return;
        }

        Core.Velocity.Z -= _gravity;
        AlignToVelocity();
    }

    // Slot 44 (GC:100BC680), before the impact: debris off the surface along the arrow's flight.
    protected override int OnTraceImpact(in CollisionInfo hit)
    {
        ClientDebrisEvents.Hit(World, hit, EngineAngles.Normalize(Core.Velocity));
        return base.OnTraceImpact(hit);
    }

    private void AlignToVelocity()
    {
        if (Core.Velocity.LengthSquared() <= 0)
        {
            return;
        }

        var matrix = Aligned(World.WorldMatrix(Index).Translation, Vector3.Normalize(Core.Velocity), 0);
        World.Physics.Place(Index, matrix);
    }
}

/// <summary>A gravity-driven projectile which bounces until a configured limit or absorbing hit.</summary>
public class BouncerObject : TracerObject
{
    private CollisionFlags _absorbingObjects;
    private bool _excludeOwner;
    private int _bounces = -1;
    private float _alignmentLimit = 1;
    private string? _bounceEffect;
    private float _bounceEffectOffset;
    private int _bounceDamage;
    private DamageType _bounceDamageType;
    private float _bounceImpactForce;
    private float _elasticity = 1;
    private float _velocityFactor = 1;
    private float _friction;
    private float _gravity;

    public int BouncesLeft => _bounces;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer); writer.Write(_bounces);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "ABSORBINGOBJECTS":
                _absorbingObjects = ParseObjectMask(value, allWins: true);
                return true;
            case "EXCLUDEOWNER":
                _excludeOwner = KeyFlags.Number(value) != 0 || value.Length == 0;
                return true;
            case "NUMBOUNCES":
                _bounces = KeyFlags.Number(value);
                return true;
            case "BOUNCE_ALIGNMENTLIMIT":
                _alignmentLimit = ObjectPlacement.ParseFloat(value);
                return true;
            case "BOUNCE_EFFECT":
                _bounceEffect = value;
                return true;
            case "BOUNCE_EFFECTOFFSET":
                _bounceEffectOffset = ObjectPlacement.ParseFloat(value);
                return true;
            case "BOUNCE_DAMAGE":
                EffectKeys.Damage(value, out _bounceDamage, out _bounceDamageType, out _);
                return true;
            case "BOUNCE_IMPACTFORCE":
                _bounceImpactForce = ObjectPlacement.ParseFloat(value);
                return true;
            case "BOUNCE_ELASTICITY":
                _elasticity = ObjectPlacement.ParseFloat(value);
                return true;
            case "BOUNCE_ELASTICITY_VF":
                _velocityFactor = ObjectPlacement.ParseFloat(value);
                return true;
            case "BOUNCE_FRICTION":
                _friction = ObjectPlacement.ParseFloat(value);
                return true;
            case "GRAVITY":
                _gravity = ObjectPlacement.ParseFloat(value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        Core.Elasticity = _elasticity;
        if (_excludeOwner && Core.Physics.Primitive != PrimitiveType.None)
        {
            var state = Core.Physics;
            state.ExcludeObject = (short)Owner;
            World.Physics.SetPhysics(Index, state);
        }
    }

    protected override Vector3 OnPhysicsAcceleration(float step) => new(0, 0, -_gravity);

    protected override void BeforeMove()
    {
        if (Core.Physics.Primitive == PrimitiveType.None)
        {
            Core.Velocity.Z -= _gravity;
        }
    }

    protected override int OnImpactMessage(in CollisionInfo hit)
    {
        if (!CanHit(hit))
        {
            return 0;
        }

        // 100DC230: физическая бомба взрывается без цели и CollisionInfo; NODESTROY ждёт тайм-аут.
        if (!Flags.HasFlag(ProjectileFlags.NoDestroy))
        {
            Explode(null);
            Finish();
        }

        return 2;
    }

    protected override int OnTraceImpact(in CollisionInfo hit)
    {
        if (!CanHit(hit))
        {
            return 1;
        }

        return base.OnTraceImpact(hit);
    }

    private bool CanHit(in CollisionInfo hit)
    {
        if (World[hit.Object] is not { } target || _excludeOwner && hit.Object == Owner)
        {
            return false;
        }

        var targetFlags = target.Core.Collision;
        var direction = Core.Velocity.LengthSquared() > 0 ? Vector3.Normalize(Core.Velocity) : Vector3.UnitX;
        var alignment = Vector3.Dot(direction, hit.Plane.Normal);
        if ((_absorbingObjects & targetFlags) != 0 || _bounces == 0 || alignment > _alignmentLimit)
        {
            return true;
        }

        if (_bounces > 0)
        {
            _bounces--;
        }

        BounceEffects(hit, direction, alignment);
        PlayHitSound(hit);
        var normal = hit.Plane.Normal;
        var normalVelocity = Vector3.Dot(Core.Velocity, normal);
        var tangent = Core.Velocity - (normal * normalVelocity);
        if (Core.Physics.Primitive == PrimitiveType.None)
        {
            Core.Velocity = (tangent * (1 - _friction)) - (normal * normalVelocity * _elasticity);
            var previous = World.WorldMatrix(Index);
            var x = NormalizedOrZero(Core.Velocity);
            var z = NormalizedOrZero(Vector3.Cross(x, new Vector3(previous.M21, previous.M22, previous.M23)));
            var y = Vector3.Cross(z, x);
            World.Physics.Place(Index, new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0,
                z.X, z.Y, z.Z, 0, hit.Point.X, hit.Point.Y, hit.Point.Z, 1));
            return false;
        }

        var vertical = MathF.Abs(hit.Plane.Normal.Z);
        Core.Velocity = ((tangent * (1 - _friction)) + (normal * normalVelocity))
            * (((1 - vertical) * _velocityFactor) + vertical);
        return false;
    }

    private void BounceEffects(in CollisionInfo hit, Vector3 direction, float alignment)
    {
        if (!string.IsNullOrEmpty(_bounceEffect) && -Vector3.Dot(Core.Velocity, hit.Plane.Normal) > 0.1f)
        {
            var x = NormalizedOrZero(hit.Plane.Normal);
            var helper = MathF.Abs(hit.Plane.Normal.Y) >= 0.75f ? Vector3.UnitX : Vector3.UnitY;
            var z = NormalizedOrZero(Vector3.Cross(x, helper));
            var y = Vector3.Cross(z, x);
            var point = hit.Point + (hit.Plane.Normal * _bounceEffectOffset);
            World.Create(_bounceEffect, new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0,
                z.X, z.Y, z.Z, 0, point.X, point.Y, point.Z, 1));
        }

        if (_bounceDamage > 0 && hit.Object >= 0)
        {
            // Р15, строка 5: меняем знак оригинального n̂v·N, но сохраняем зависимость от угла.
            var force = direction * (-alignment * _bounceImpactForce);
            World.Send(hit.Object, new ObjectMessage(GameMessages.Damage, Sender: Owner,
                Data: new DamageInfo((ushort)Math.Clamp(_bounceDamage, 0, ushort.MaxValue), _bounceDamageType, hit.HitCode)
                { Point = hit.Point, Force = force, Direction = force, Collision = hit }));
        }
    }
}

/// <summary>An instantaneous long trace used by crossbows and sniper arrows.</summary>
public sealed class InstantObject : ProjectileObject
{
    private float _moveOut;
    private float _startOffset;
    private float _velocityOffsetFactor;
    private string? _soundLrp;

    protected override void Impact(in CollisionInfo hit)
    {
        var character = ((World[hit.Object]?.Core.Collision ?? CollisionFlags.None) & CollisionFlags.Character) != 0;
        CreateAttachment(hit, character);
        Explode(hit);
        PlayHitSound(hit, scaleByImpact: false);
        Finish();
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "MOVEOUT":
                _moveOut = ObjectPlacement.ParseFloat(node.Value);
                return true;
            case "STARTOFFSET":
                _startOffset = ObjectPlacement.ParseFloat(node.Value);
                return true;
            case "VELOCITYOFFSETFACTOR":
                _velocityOffsetFactor = ObjectPlacement.ParseFloat(node.Value);
                return true;
            case "SOUND_LRP":
                _soundLrp = node.Value.Trim();
                return true;
            case "ALIGNED_EXPLOSION":
            case "REFLECT_EXPLOSION":
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        var matrix = World.WorldMatrix(Index);
        var direction = Vector3.Normalize(new Vector3(matrix.M11, matrix.M12, matrix.M13));
        var range = Owner >= 0 && World[Owner] is CharacterObject character ? character.State.FarPlane : 500;
        var ownerVelocity = Owner >= 0 ? World[Owner]?.Core.Velocity ?? Vector3.Zero : Vector3.Zero;
        // GC100E3A40: STARTOFFSET/VELOCITYOFFSETFACTOR укорачивают модель, а не трассу звука.
        var renderOffset = _startOffset + (Vector3.Dot(ownerVelocity, direction) * _velocityOffsetFactor);
        var from = matrix.Translation;
        var to = from + (direction * range);
        var hit = CollisionInfo.Create() with { TraceMode = 2 };
        var hits = World.Physics.IntersectLine(from, to, CollisionFlags.Projectile, CollisionObjects,
            (MediumFlags)0x0B, Owner, true, ref hit) && hit.IsHit;
        var soundFrom = (Passport?.MuzzleWeapon ?? Passport?.Weapon) is { } weapon
            && World[Owner] is CharacterObject shooter && shooter.MuzzlePosition(weapon) is { } muzzle ? muzzle : from;
        // GC100E4B80: полный отрезок до попадания/дальности, перед звуком удара, всем клиентам.
        World.PlaySound(soundFrom, World.SoundNumber(_soundLrp), mode: 2,
            direction: (hits ? hit.Point : to) - soundFrom);
        if (hits)
        {
            var length = Math.Max(0, Vector3.Distance(from, hit.Point) - renderOffset - _moveOut);
            Core.Anim1 = (short)Math.Clamp((int)(length * 10), 0, short.MaxValue);
            World.Physics.PlaceAt(Index, hit.Point - (direction * _moveOut));
            OnTraceImpact(hit);
        }
        else
        {
            Core.Anim1 = (short)Math.Clamp((int)(Math.Max(0, range - renderOffset) * 10), 0, short.MaxValue);
            World.Physics.PlaceAt(Index, to);
            Finish();
        }
    }
}

/// <summary>A projectile which accelerates and turns toward a generation-safe target.</summary>
public class HomingObject : TracerObject
{
    private CollisionFlags _targetObjects = CollisionFlags.Character;
    private float _startDelay;
    private float _startFade = 1;
    private float _acceleration;
    private float _startTurnDistance;
    private float _endTurnDistance;
    private float _contraTurnHelp;
    private float _maximumPitch;
    private float _pitchReduction = 1;
    private float _banking;
    private float _maximumBanking;
    private float _bankReduction = 1;
    private float _minimumVelocity;
    private float _maximumVelocity = float.MaxValue;
    private ObjectReference _target = ObjectReference.None;
    private bool _turning;

    public int HomingTarget => World.Resolve(_target);

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_target.Index); writer.Write(_target.Generation); writer.Write(_turning);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "HOMING_TARGETOBJECTS": _targetObjects = ParseObjectMask(value); return true;
            case "HOMING_STARTDELAY": _startDelay = KeyFlags.Ticks(value); return true;
            case "HOMING_STARTFADE": _startFade = Math.Max(1, KeyFlags.Ticks(value)); return true;
            case "HOMING_ACCELERATION": case "ACCELERATION": _acceleration = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_STARTTURNDISTANCE": case "STARTTURNDISTANCE": _startTurnDistance = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_ENDTURNDISTANCE": case "ENDTURNDISTANCE": _endTurnDistance = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_CONTRATURNHELP": case "CONTRATURNHELP": _contraTurnHelp = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_MAXPITCH": case "MAXPITCH": _maximumPitch = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_PITCHREDUCTION": case "PITCHREDUCTION": _pitchReduction = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_BANKING": _banking = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_MAXBANKING": _maximumBanking = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_BANKREDUCTION": _bankReduction = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_MINVELOCITY": case "MINVELOCITY": _minimumVelocity = ObjectPlacement.ParseFloat(value); return true;
            case "HOMING_MAXVELOCITY": case "MAXVELOCITY": _maximumVelocity = ObjectPlacement.ParseFloat(value); return true;
            default: return base.OnEvalKey(key, node);
        }
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        AcquireTarget();
        if (HomingTarget < 0)
        {
            _target = Passport?.Target ?? ObjectReference.None;
        }
    }

    protected override void BeforeMove()
    {
        var target = HomingTarget;
        var age = World.Tick - Core.AnimationTick;
        if (target < 0 || age < _startDelay || Core.Velocity.LengthSquared() <= 0)
        {
            return;
        }

        var bounds = World.Physics.Bounds(target);
        var aim = (bounds.Min + bounds.Max) * 0.5f + new Vector3(0, 0, 5.25f);
        var delta = aim - World.WorldMatrix(Index).Translation;
        var distance = delta.Length();
        if (distance <= 0.001f)
        {
            return;
        }

        if (!_turning && distance > _startTurnDistance)
        {
            _turning = true;
        }
        else if (_turning && distance < _endTurnDistance)
        {
            _turning = false;
        }

        var previousVelocity = Core.Velocity;
        var desired = delta / distance;
        var fade = Math.Clamp(age / _startFade, 0, 1);
        if (_turning)
        {
            Core.Velocity += desired * (_acceleration * fade);
        }

        var speed = Core.Velocity.Length();
        if (speed <= 0)
        {
            return;
        }

        var direction = Core.Velocity / speed;
        if (_turning && Vector3.Dot(direction, desired) < -0.8f && _contraTurnHelp != 0)
        {
            direction += Vector3.Cross(Vector3.UnitZ, direction) * (_contraTurnHelp / speed);
            direction = Vector3.Normalize(direction);
        }

        if (_maximumPitch > 0)
        {
            direction.Z = MathF.Abs(direction.Z) > _maximumPitch
                ? MathF.CopySign(_maximumPitch, direction.Z) : direction.Z * _pitchReduction;
            var horizontal = new Vector2(direction.X, direction.Y).Length();
            if (horizontal > 0)
            {
                var factor = MathF.Sqrt(Math.Max(0, 1 - (direction.Z * direction.Z))) / horizontal;
                direction.X *= factor;
                direction.Y *= factor;
            }
        }

        // No Math.Clamp: an inverted template range (min over max) must not throw. The original
        // pins the floor first, so the ceiling wins when they cross.
        if (speed < _minimumVelocity) { speed = _minimumVelocity; }
        if (speed > _maximumVelocity) { speed = _maximumVelocity; }
        Core.Velocity = direction * speed;
        var previousMatrix = World.WorldMatrix(Index);
        var matrix = Aligned(previousMatrix.Translation, direction, 0);
        if (_banking > 0)
        {
            var right = new Vector3(previousMatrix.M21, previousMatrix.M22, previousMatrix.M23);
            var up = new Vector3(previousMatrix.M31, previousMatrix.M32, previousMatrix.M33)
                + (right * (Vector3.Dot(Core.Velocity - previousVelocity, right) * _banking));
            var horizontal = new Vector2(up.X, up.Y).Length();
            var factor = horizontal > _maximumBanking ? _maximumBanking / horizontal : _bankReduction;
            up.X *= factor;
            up.Y *= factor;
            up.Z = Math.Max(up.Z, MathF.Sqrt(Math.Max(0, 1 - (_maximumBanking * _maximumBanking))));
            var y = Vector3.Cross(up, direction);
            if (y.LengthSquared() > 0)
            {
                y = Vector3.Normalize(y);
                var z = Vector3.Cross(direction, y);
                matrix = new Matrix4x4(direction.X, direction.Y, direction.Z, 0, y.X, y.Y, y.Z, 0,
                    z.X, z.Y, z.Z, 0, matrix.M41, matrix.M42, matrix.M43, 1);
            }
        }

        World.Physics.Place(Index, matrix);
    }

    private void AcquireTarget()
    {
        var matrix = World.WorldMatrix(Index);
        var from = matrix.Translation;
        var direction = Vector3.Normalize(new Vector3(matrix.M11, matrix.M12, matrix.M13));
        var hit = CollisionInfo.Create() with { TraceMode = 2 };
        if (World.Physics.IntersectLine(from, from + (direction * 2000), CollisionFlags.Projectile,
                CollisionObjects, (MediumFlags)0x0B, Owner, true, ref hit) && hit.IsHit
                && World[hit.Object] is { } target && (target.Core.Collision & _targetObjects) != 0
                // Ремейк (decisions.md 56): союзника стрелявшего снаряд не преследует.
                && !(World[Owner] is CharacterObject shooter && target is CharacterObject other && shooter.IsAlly(other)))
        {
            _target = World.Reference(hit.Object);
        }
    }
}

/// <summary>A homing projectile which announces its configured skeleton animation to the game.</summary>
public sealed class HomingSkelAnimObject : HomingObject
{
    private string? _animation;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "ANIMATION")
        {
            _animation = node.Value.Trim();
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        base.OnInitInstance(parameters, data);
        if (!string.IsNullOrEmpty(_animation))
        {
            World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.HomingAnimation, Sender: Index, Data: _animation));
        }
    }
}
