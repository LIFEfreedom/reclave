using System.Globalization;
using System.Numerics;
using System.Text;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Engine;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;

namespace Reclave.Game.Server;

public sealed partial class CharacterObject
{

    /// <summary>Radius a melee blade's segments are grown by against characters (trace mode
    /// <see cref="MeleeThickTraceMode"/>): an edge graze the thin lines miss still cuts. Walls
    /// and triggers keep the thin lines, as the original's sweep gave them.</summary>
    private const float MeleeBladeRadius = 5;
    private const int MeleeThickTraceMode = 3;

    // The F9/trace solid dump's throttle for this character as a victim (diagnostic only).
    private int _traceSolidTick = int.MinValue;
    private int _traceSolidIndex = -1;

    private RpgMelee? _melee;
    private int _meleeAttack;
    private int _meleeAnimation;
    private int _meleeCombo;
    private int _meleeNext;
    private int _meleeComboStart;
    private float _meleeEventCursor;
    private bool _meleeWindow;
    private bool _meleeRequested;
    private Matrix4x4 _meleePrevious;
    private int _meleePreviousTick = int.MinValue;
    private int _meleeCharacterDelay;
    private int _meleeTriggerDelay;
    private int _meleeWorldDelay;
    private void ActivateMelee(RpgMelee melee)
    {
        if (ReferenceEquals(_melee, melee) && Core.Anim2 == _meleeAnimation)
        {
            _meleeRequested = true;
            return;
        }

        var attack = SelectMeleeAttack(melee);
        StartMelee(melee, attack, combo: 0);
    }

    private int SelectMeleeAttack(RpgMelee melee)
    {
        if (melee.NumBasic == 7)
        {
            if ((Core.Flags & CharacterFlags.Crouching) != 0)
            {
                return 6;
            }

            if (Core.Velocity.Z > 2)
            {
                return 5;
            }

            var speed = new Vector2(Core.Velocity.X, Core.Velocity.Y).LengthSquared();
            if (speed <= 0.01f)
            {
                return 0;
            }

            var direction = State.MoveDirection;
            if (direction is >= 96 and <= 160)
            {
                return 2;
            }

            if (direction is > 32 and < 96)
            {
                return 3;
            }

            return direction is > 160 and < 224 ? 4 : 1;
        }

        var count = Math.Max(1, new Vector2(Core.Velocity.X, Core.Velocity.Y).LengthSquared() > 0.01f && melee.NumForward > 0
            ? melee.NumForward
            : melee.NumBasic);
        return World.Random(count);
    }

    private void StartMelee(RpgMelee melee, int attack, int combo)
    {
        if (!melee.Attacks.TryGetValue(attack, out var definition))
        {
            return;
        }

        var animation = AnimationReferences.Parse(World.Resources, definition.Animation);
        if (Animations.Find(animation) is not { } sequence)
        {
            return;
        }

        _melee = melee;
        MeleeTrail(melee, true);
        _meleeAttack = attack;
        _meleeAnimation = animation;
        _meleeCombo = combo;
        _meleeNext = definition.Next;
        _meleeComboStart = State.Clock;
        _meleeEventCursor = 0;
        _meleeWindow = false;
        _meleeRequested = false;
        _meleePreviousTick = int.MinValue;
        _meleeCharacterDelay = _meleeTriggerDelay = _meleeWorldDelay = 0;
        SetFullBody(animation);
        Rpg.Attribute("wait").Current = Math.Max(1,
            (int)MathF.Ceiling((sequence.Duration * TickTime.PerSecond + 2) / Math.Max(0.01f, melee.AnimationTimeScale)));
        World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(melee.SoundCast));
    }

    private void TickMelee()
    {
        _meleeCharacterDelay = Math.Max(0, _meleeCharacterDelay - 1);
        _meleeTriggerDelay = Math.Max(0, _meleeTriggerDelay - 1);
        _meleeWorldDelay = Math.Max(0, _meleeWorldDelay - 1);
        if (_melee is not { } melee)
        {
            return;
        }

        var closeWindow = false;
        var specialImpact = false;
        if (Animations.Find(_meleeAnimation) is { } sequence)
        {
            var until = Math.Max(0, State.Clock - Core.AnimationTick) * TickTime.Seconds
                * Math.Max(0.01f, melee.AnimationTimeScale) + 0.1f;
            int? key;
            while ((key = sequence.FindEvent(ref _meleeEventCursor, until, 0x3C)) is not null)
            {
                var e = sequence.Keys[key.Value].Event;
                // GC:100C4140: типы 1/2 не зависят от C; параметр читает только тип 10.
                var open = e.Type == 1 || (e.Type == 10 && e.C != 0);
                if (open && !_meleeWindow)
                {
                    _meleeWindow = true;
                    World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(melee.SoundSwing));
                }

                if (e.Type == 2 || (e.Type == 10 && e.C == 0))
                {
                    if (e.Type == 10 && !_meleeWindow)
                    {
                        _meleeWindow = true;
                    }
                    else
                    {
                        closeWindow = true;
                    }
                }

                // GC:100C4140: запрос сохраняется до события продолжения, без срока от начала удара.
                if ((e.Type == 20 || ((e.Type is 0 or 2) && e.C == 1)) && _meleeRequested && _meleeNext > 0)
                {
                    StartMelee(melee, _meleeNext, _meleeCombo + 1);
                    return;
                }

                // GC:100C4140/100C4F40: удар о землю создаёт SPAWN_SPECIAL даже без контакта.
                if (e.Type is 6 or 21 && _meleeCharacterDelay == 0)
                {
                    specialImpact = true;
                }
            }
        }

        if (melee is RpgUnarmed unarmed)
        {
            SweepUnarmed(unarmed);
        }
        else if (HeldItemMatrix(melee) is { } current)
        {
            if (_meleeWindow)
            {
                SweepMelee(melee, _meleePreviousTick + 1 == World.Tick ? _meleePrevious : current, current);
            }

            if (specialImpact && _meleeCharacterDelay == 0
                && World.Files.GetXmd(ResourceNames.Model(melee.Model!))?.Skeleton is { AttachPoints.Count: > 3 } skeleton)
            {
                var handle = Vector3.Transform(skeleton.AttachPoints[2], current);
                var tip = Vector3.Transform(skeleton.AttachPoints[3], current);
                CreateMeleeEffect(melee.SpawnSpecial, melee, tip, EngineAngles.Normalize(tip - handle), -1, special: true);
            }

            _meleePrevious = current;
            _meleePreviousTick = World.Tick;
        }

        // Закрывающее событие ещё оставляет заметание текущего тика (GC:100C4140).
        if (closeWindow)
        {
            _meleeWindow = false;
        }

        if (Core.Anim2 != _meleeAnimation)
        {
            MeleeTrail(melee, false);
            _melee = null;
            _meleeWindow = false;
        }
    }

    // evolveclienttrail of the attacking item in the hand that holds it (GC:100C4720 at the attack's
    // start, 100C4140 when its animation is over): its client records the weapon's trail meanwhile.
    private void MeleeTrail(RpgItem item, bool on)
    {
        ref var visual = ref ReferenceEquals(Rpg.Inventories[1].Equipped, item) ? ref State.ShieldVisual : ref State.WeaponVisual;
        visual = on ? (ushort)(visual | CharacterItemFlags.EvolveClientTrail) : (ushort)(visual & ~CharacterItemFlags.EvolveClientTrail);
    }

    private Matrix4x4? HeldItemMatrix(RpgItem item, float timeOffset = 0)
    {
        if (Pose(timeOffset) is not { } pose || item.Model is not { Length: > 0 }
            || World.Files.GetXmd(ResourceNames.Model(item.Model)) is not { } model)
        {
            return null;
        }

        var grip = model.Skeleton is { AttachPoints.Count: > 0 } skeleton ? skeleton.AttachPoints[0] : Vector3.Zero;
        return pose.ItemMatrix(item.AttachRotationTrack, item.AttachPoint, grip, item.AttachAngles.Y, item.AttachAngles.Z);
    }

    private void SweepMelee(RpgMelee melee, in Matrix4x4 previous, in Matrix4x4 current)
    {
        if (World.Files.GetXmd(ResourceNames.Model(melee.Model!))?.Skeleton is not { AttachPoints.Count: > 3 } skeleton)
        {
            return;
        }

        var oldHandle = Vector3.Transform(skeleton.AttachPoints[2], previous);
        var oldTip = Vector3.Transform(skeleton.AttachPoints[3], previous);
        var newHandle = Vector3.Transform(skeleton.AttachPoints[2], current);
        var newTip = Vector3.Transform(skeleton.AttachPoints[3], current);
        var center = World.WorldMatrix(Index).Translation + new Vector3(0, 0, State.Height);
        // GC:100C4F40: every line of the sweep gives its contact the tip's move as the blow's direction.
        var direction = EngineAngles.Normalize(newTip - oldTip);
        if (World.DiagnosticMeleeTrace is { } sweepTrace)
        {
            var at = World.WorldMatrix(Index).Translation;
            sweepTrace(FormattableString.Invariant(
                $"tick {World.Tick} attacker {Index} sweep centre ({Relative(center, at)}) oldHandle ({Relative(oldHandle, at)}) oldTip ({Relative(oldTip, at)}) newHandle ({Relative(newHandle, at)}) newTip ({Relative(newTip, at)}){NearbyTrace(at)}"));
        }

        Strike(melee, center, oldHandle, direction);
        Strike(melee, oldHandle, oldTip, direction);
        for (var i = 0; i <= 8; i++)
        {
            var fraction = i * 0.125f;
            Strike(melee, Vector3.Lerp(oldHandle, oldTip, fraction), Vector3.Lerp(newHandle, newTip, fraction), direction);
        }
    }

    private void SweepUnarmed(RpgUnarmed melee)
    {
        if (_meleePreviousTick == World.Tick || Pose() is not { } pose
            || World.Files.GetXmd(World.Resources.NameOf(Core.Model0))?.Skeleton is not { } skeleton
            || (uint)melee.AttachRotationTrack >= (uint)pose.Pose.Matrices.Length
            || (uint)melee.AttachPoint >= (uint)skeleton.AttachPoints.Count)
        {
            return;
        }

        var current = pose.Pose.Matrices[melee.AttachRotationTrack];
        current.Translation = Vector3.Transform(skeleton.AttachPoints[melee.AttachPoint], current);
        // GC:100C5670: заметание только между соседними тактами активной атаки.
        if (_meleePreviousTick + 1 == World.Tick)
        {
            if (World.DiagnosticMeleeTrace is { } fistTrace)
            {
                var at = World.WorldMatrix(Index).Translation;
                fistTrace(FormattableString.Invariant(
                    $"tick {World.Tick} attacker {Index} unarmed fist ({Relative(current.Translation, at)}){NearbyTrace(at)}"));
            }

            var state = PhysicsState.Default;
            state.SetPrimitive(PrimitiveType.Box, new Vector3(melee.HitRadius));
            state.Flags = PhysicsFlags.Rotation;
            state.Collision = CollisionFlags.Projectile;
            state.Intersection = CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject | CollisionFlags.Character;
            var steps = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(_meleePrevious.Translation, current.Translation) / state.MaxSafeDistance));
            var from = _meleePrevious;
            for (var step = 1; step <= steps; step++)
            {
                var to = Matrix4x4.Lerp(_meleePrevious, current, step / (float)steps);
                var info = CollisionInfo.Create();
                if (World.Physics.IntersectState(-1, state, from, to, Index, ref info))
                {
                    // GC:100C5670: the blow's direction is the fist's move between the ticks.
                    if (info.IsHit) { ApplyMeleeHit(melee, info, EngineAngles.Normalize(current.Translation - _meleePrevious.Translation)); }
                    break;
                }
                from = to;
            }
        }
        _meleePrevious = current;
        _meleePreviousTick = World.Tick;
    }

    private void Strike(RpgMelee melee, Vector3 from, Vector3 to, Vector3 direction)
    {
        var info = CollisionInfo.Create() with { TraceMode = 2 };
        var hit = World.Physics.IntersectLine(from, to, CollisionFlags.Projectile,
            CollisionFlags.PhysModel | CollisionFlags.Character, MediumFlags.Solid | MediumFlags.PhysSolid,
            Index, true, ref info);
        if (World.DiagnosticMeleeTrace is { } trace)
        {
            var at = World.WorldMatrix(Index).Translation;
            trace(FormattableString.Invariant(
                $"tick {World.Tick} attacker {Index} seg ({Relative(from, at)})->({Relative(to, at)}) hit {(hit && info.IsHit ? info.Object : -1)} code {(hit && info.IsHit ? info.HitCode : -1)} point ({(hit && info.IsHit ? Relative(info.Point, at) : "-")})"));
        }

        if (!hit || !info.IsHit)
        {
            // The thin lines missed: a blade has width. Against characters only, the same
            // segment with the body grown by MeleeBladeRadius (trace mode 3) catches an edge
            // graze through a robe or past a limb; walls and triggers keep the thin result.
            var thick = CollisionInfo.Create() with { TraceMode = MeleeThickTraceMode };
            hit = World.Physics.IntersectLine(from, to, CollisionFlags.Projectile,
                    CollisionFlags.Character, MediumFlags.Solid | MediumFlags.PhysSolid,
                    Index, true, ref thick) && thick.IsHit;
            if (!hit)
            {
                return;
            }

            info = thick;
            if (World.DiagnosticMeleeTrace is { } thickTrace)
            {
                var at = World.WorldMatrix(Index).Translation;
                thickTrace(FormattableString.Invariant(
                    $"tick {World.Tick} attacker {Index} seg-thick ({Relative(from, at)})->({Relative(to, at)}) hit {info.Object} code {info.HitCode} point ({Relative(info.Point, at)})"));
            }
        }

        ApplyMeleeHit(melee, info, direction);
    }

    private static string Relative(Vector3 point, Vector3 origin) => FormattableString.Invariant(
        $"{point.X - origin.X:0.0},{point.Y - origin.Y:0.0},{point.Z - origin.Z:0.0}");

    // Diagnostic only: the other characters within 160 units of a sweep, with health, so a
    // missed swing's dump says who stood where. Empty in play (the trace is null).
    private string NearbyTrace(Vector3 at)
    {
        var nearby = new StringBuilder();
        foreach (var other in World.Objects.OfType<CharacterObject>())
        {
            if (other.Index == Index) { continue; }
            var delta = World.WorldMatrix(other.Index).Translation - at;
            if (delta.LengthSquared() > 160f * 160f) { continue; }
            nearby.Append(FormattableString.Invariant(
                $" [{other.Index} {other.Name} at ({Relative(delta, Vector3.Zero)}) hp {other.State.Health} team {other.Team}]"));
        }

        return nearby.ToString();
    }

    // The box of a convex XMD solid from its planes: every vertex is the meeting of three
    // planes that leaves the point inside all of them. Diagnostic only.
    private static (Vector3 Min, Vector3 Max)? LocalBounds(XmdSolid solid)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        var found = false;
        for (var a = 0; a < solid.Planes.Count; a++)
        {
            for (var b = a + 1; b < solid.Planes.Count; b++)
            {
                for (var c = b + 1; c < solid.Planes.Count; c++)
                {
                    var (n1, n2, n3) = (solid.Planes[a].Normal, solid.Planes[b].Normal, solid.Planes[c].Normal);
                    var denominator = Vector3.Dot(n1, Vector3.Cross(n2, n3));
                    if (MathF.Abs(denominator) < 1e-9f) { continue; }
                    var point = ((-solid.Planes[a].D * Vector3.Cross(n2, n3))
                        + (-solid.Planes[b].D * Vector3.Cross(n3, n1))
                        + (-solid.Planes[c].D * Vector3.Cross(n1, n2))) / denominator;
                    var inside = true;
                    foreach (var plane in solid.Planes)
                    {
                        if (Vector3.Dot(plane.Normal, point) + plane.D > 1e-3f) { inside = false; break; }
                    }

                    if (!inside) { continue; }
                    found = true;
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                }
            }
        }

        return found ? (min, max) : null;
    }

    // GC:100C4AA0: a character takes the blow; any other object or the world takes damage and shows
    // debris off its surface (ClientDebris '@') once its delay has run out.
    private void ApplyMeleeHit(RpgMelee melee, in CollisionInfo info, Vector3 direction)
    {
        if (World[info.Object] is CharacterObject)
        {
            if (_meleeCharacterDelay == 0)
            {
                HitCharacter(melee, info.Object, info.Point, info.HitCode, info.Plane.Normal, info);
            }

            return;
        }

        ref readonly var physics = ref World[info.Object]!.Core;
        var trigger = (physics.Collision & CollisionFlags.Trigger) != 0;
        ref var delay = ref trigger ? ref _meleeTriggerDelay : ref _meleeWorldDelay;
        if (delay == 0)
        {
            delay = 10;
            World.Send(info.Object, new ObjectMessage(GameMessages.Damage, Sender: Index,
                Data: new DamageInfo((ushort)Math.Clamp(melee.Damage, 0, ushort.MaxValue), melee.DamageType)
                { Point = info.Point }));
            World.PlaySound(info.Point, World.SoundNumber(melee.SoundHitWorld));
            ClientDebrisEvents.Hit(World, info, direction);
            if (melee.Damage > 0)
            {
                CreateMeleeEffect(melee.SpawnHit, melee, info.Point, info.Plane.Normal, info.Object);
                if (_meleeCombo >= 2)
                {
                    CreateMeleeEffect(melee.SpawnSpecial, melee, info.Point, info.Plane.Normal, info.Object, special: true);
                }
            }
        }
    }

    private void HitCharacter(RpgMelee melee, int target, Vector3 point, int location, Vector3 normal, CollisionInfo? collision = null)
    {
        _meleeCharacterDelay = 10;
        var skill = Rpg.Skill(melee.Skill) / 256f;
        var amount = melee.Damage * melee.Multiplier(_meleeCombo) * skill;
        var type = _meleeCombo >= 2 ? melee.DamageType & ~DamageType.Blockable : melee.DamageType;
        var forward = Vector3.TransformNormal(Vector3.UnitX, EngineAngles.Matrix(_motion.Look));
        var damage = new DamageInfo((ushort)Math.Clamp((int)amount, 0, ushort.MaxValue), type, location, melee.StunDuration)
        {
            Point = point,
            Force = forward * melee.ImpactForce * skill,
            Direction = -forward,
            Effect = melee.DamageEffect,
            Collision = collision,
            // A blow the defender held for its block (decisions.md, «Выбрано пользователем» 20) sounds
            // and spawns its hit when it lands; such a blow is blockable, so never a combo's special.
            Landed = landed =>
            {
                if (landed > 0 && ReferenceEquals(World[Index], this))
                {
                    World.PlaySound(point, World.SoundNumber(melee.SoundHitCharacter));
                    CreateMeleeEffect(melee.SpawnHitPlayer ?? melee.SpawnHit, melee, point, normal, target);
                }
            },
        };
        var dealt = World.Send(target, new ObjectMessage(GameMessages.Damage, Sender: Index, Data: damage));
        if (World.DiagnosticMeleeTrace is { } hitTrace)
        {
            hitTrace(FormattableString.Invariant(
                $"tick {World.Tick} attacker {Index} HIT character {target} amount {(int)amount} dealt {dealt} hp {(World[target] is CharacterObject victim ? victim.State.Health : -1)}"));
        }

        if (dealt > 0)
        {
            World.PlaySound(point, World.SoundNumber(melee.SoundHitCharacter));
            CreateMeleeEffect(melee.SpawnHitPlayer ?? melee.SpawnHit, melee, point, normal, target);
            if (_meleeCombo >= 2)
            {
                CreateMeleeEffect(melee.SpawnSpecial, melee, point, normal, target, special: true);
            }
        }
    }

    private void CreateMeleeEffect(string? template, RpgMelee melee, Vector3 point, Vector3 normal, int target, bool special = false)
    {
        if (string.IsNullOrEmpty(template))
        {
            return;
        }

        var passport = new EffectPassport
        {
            Character = Rpg,
            Weapon = melee,
            WeaponDamage = melee.Damage,
            WeaponDamageType = melee.DamageType,
            DamageEffect = melee.DamageEffect,
            Exclude0 = special ? World.Reference(Index) : ObjectReference.None,
            Exclude1 = special ? World.Reference(target) : ObjectReference.None,
        };
        World.Create(template, EffectMatrix(point, normal), Index, data: passport);
    }

}
