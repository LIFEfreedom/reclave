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
    /// <summary>Ticks a dead player waits before the attack button asks to appear again (this+916).</summary>
    public const int RespawnDelay = 30;

    /// <summary>Ticks an NPC's body stays without keepbody (cd+1772).</summary>
    public const int CorpseTicks = 400;
    private int _team = -1;
    private readonly float[][] _damageFactors = FactorTable(5, 1);
    private readonly float[][] _protectionFactors = FactorTable(6, 1, suffocate: 0);
    private string? _dropItem;

    // +932: no damage at all — PHYS_IMMUNE 1, 0x100D and AI_ONSTART_IMMUNE set the one byte (10147860,
    // 10152EE0, 100B02E0), and 10151000 leaves before any of the damage's effects.
    private bool _immune;
    private int _checkpointImmuneUntil;
    private int _spawnAnimation = -1;
    private int[] _deathAnimations = [];
    private int _forced = -1;
    private int _forcedStart;
    private int _spawnSound;
    private int _teleportSound;
    private string? _spawnEffectCenter;
    private string? _spawnEffectGround;
    private string? _teleportEffect;
    private string? _timeoutEffectCenter;
    private string? _timeoutEffectGround;
    private int _timeoutSound;
    private int _timeoutTick;
    private string? _damageEffect;
    private string? _deathEffect;
    private int _immobileTicks;
    private int _respawnDelay;
    private int _stunTicks;
    private int _painPause;
    private bool _deadBoxPending;
    private ObjectReference _staffShield = ObjectReference.None;

    private int StaffShield => World.Resolve(_staffShield);
    internal void AiDrain(int amount)
    {
        if (amount < 0) { World.Send(Index, new ObjectMessage(GameMessages.Heal, -amount)); }
        else
        {
            var health = Rpg.Attribute("health");
            health.Current = Math.Max(Ai.Immortal, health.Current - amount);
            SyncHealthFromRpg();
            if (health.Current <= 0) { Die(-1, DamageType.None); }
        }
    }
    public bool IsDead => (Core.Flags & CharacterFlags.Dead) != 0;

    /// <summary>TEAM: −1 none, 0 the players'.</summary>
    public int Team => _team;

    /// <summary>
    /// Another character on this one's side: the same non-negative team (GC:10151000), the same camp,
    /// a summoner and its companions (ReviewV9 G9-1), or team-mates of a match (every player there is
    /// team −4, decisions.md 41).
    /// </summary>
    internal bool IsAlly(CharacterObject other)
        => other != this && ((_team >= 0 && other.Team == _team) || other.Camp == Camp
            || (World[ServerWorld.GameObjectIndex] is GameObject game && game.MatchAllies(this, other)));

    /// <summary>Takes no damage (+932: PHYS_IMMUNE 1, 0x100D with P0 = 1, AI_ONSTART_IMMUNE).</summary>
    public bool IsImmune => _immune || State.Clock < _checkpointImmuneUntil;
    /// <summary>
    /// Death (1014FC80): the dead box — the original left the living one when it did not fit, the
    /// remake tries again every tick (Р15, physics.md п. 11) —, the body hidden with HIDEWHENDEAD, an
    /// NPC's body gone after 400 ticks unless keepbody, the game told (0x12B: the player number, the
    /// damage type, the killer), a death animation of DEATHANIMS — one of the first four at random when
    /// it moves at 1 or more, the fifth otherwise —, the dying state, immobile and not turning, voice
    /// line 27, its looping sounds off. Equipped items are deactivated and DROPITEM is created;
    /// checkpoints and effects come with their stages.
    /// </summary>
    public void Die(int killer, DamageType type)
    {
        if (IsDead)
        {
            return;
        }

        // Blows held for the block were aimed at the body before its death or checkpoint.
        _heldBlows.Clear();

        (World[ServerWorld.GameObjectIndex] as GameObject)?.RecordCoopDeath(Index);
        if (World[ServerWorld.GameObjectIndex] is GameObject game && game.ConsumeCheckpoint(Index) is { } checkpoint)
        {
            // GC:1014FC80 сохраняет это же тело и инвентарь, а не создаёт нового персонажа.
            // Р15: перенесённый к точке герой больше не управляет прежней осадной машиной.
            if (_mount != ObjectReference.None) { Dismount(); }
            Rpg.Attribute("health").Current = Rpg.Attribute("maxhealth").Current;
            SyncHealthFromRpg();
            // ReviewV4 #235 (W5-3): the original 1014FC80 charges the full price even
            // past zero - in a campaign Coins is the party's shared purse (decision 27),
            // which goes into debt; outside a campaign the hero's own coin does.
            Coins -= checkpoint.Cost; State.HudCoins = Coins;
            var at = World.WorldMatrix(checkpoint.Index); at.Translation += Vector3.UnitZ;
            _checkpointImmuneUntil = State.Clock + 4;
            PlaceAtCheckpoint(at); World.Physics.SetVelocity(Index, Vector3.Zero);
            State.Move = Vector3.Zero; State.Buttons = 0;
            // ReviewV4 G4-3 + ReviewV5 #256: the respawn clears the interrupted actions —
            // a held bomb, a queued shot, a melee swing and a potion in progress do not
            // survive the checkpoint (the body and the inventory do). Unlike the original
            // 1014FC80 (a Summon countdown survives there) and unlike a real death below
            // (which also drops the reload follow-up and the block, and releases the
            // secondary): decided by the owner, decisions.md item 25.
            if (_melee is { } swing) { MeleeTrail(swing, false); }
            _melee = null;
            if (_heldWeapon is { } held) { held.Deactivate(Rpg); }
            _heldWeapon = _pendingWeapon = null;
            // ReviewV7 G7-2: the bow pair resets too, as in a real death below - a
            // sniper bow left in ChargeLoop fired at once after the revival.
            _bowStage = BowStage.None; _bowAnimationEnd = -1;
            // ReviewV5 #255: a checkpoint cuts the drink short - run its ending (the last
            // worn potion gives way to the shield) instead of leaving the bottle in hand.
            FinishPotionUse();
            _potionWaiting = null;
            World.PlayerOfObject(Index)?.Queue.Clear();
            World.Send(checkpoint.Index, new ObjectMessage(0x13C, Sender: Index));
            return;
        }

        Rpg.DeactivateEquipped(0);
        Rpg.DeactivateEquipped(1);
        Dismount();
        _potionUse = null; _potionWaiting = null; _potionRestore = null; _potionStage = 0; _potionWasEquipped = false;
        _heldWeapon = _pendingWeapon = null;
        _weaponAfterReload = false;
        _bowStage = BowStage.None; _bowAnimationEnd = -1;
        ReleaseSecondary();
        Core.Flags &= ~CharacterFlags.Blocking;
        if (_melee is { } melee)
        {
            MeleeTrail(melee, false);
        }

        _melee = null;
        DropItem();

        _deadBoxPending = !CharacterStep.SetPhysics(Side, Index, ref State, ref _motion, CharacterPhysicsType.Dead);
        if (_hideWhenDead)
        {
            Core.Flags |= CharacterFlags.Noclip;
        }

        Core.Flags |= CharacterFlags.Dead;
        State.BattleIntensity = 0;
        Brain.Died(killer);

        // The life tick now says when the body goes: never for a player's or a kept one.
        State.LifeTick = State.PlayerNumber < 0 && (_keyFlags & CharacterKeyFlags.KeepBody) == 0 ? State.Clock + CorpseTicks : 0;

        if (CharacterStep.AnimationStateOf(Core) == 6)
        {
            CharacterStep.SetAnimationState(ref Core, 0);
        }

        World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.CharacterKilled, State.PlayerNumber, (int)type << 16, killer));
        _respawnDelay = RespawnDelay;
        if (_deathAnimations.Length >= 5)
        {
            var index = EngineAngles.Length(Core.Velocity) >= 1 ? (int)(World.RandomFraction() * 0.99999 * 4) : 4;
            SetFullBody(_deathAnimations[index]);
        }

        CharacterStep.SetAnimationState(ref Core, 6);
        Core.Flags |= CharacterFlags.Immobile | CharacterFlags.Hidden;
        PlayDialogue(CharacterLines.Death);
        Core.Sound0 = 0;
        Core.Sound1 = 0;
        if (CreateEffect(_deathEffect, World.WorldMatrix(Index), killer) is { } death && death >= 0)
        {
            World.SetParent(death, Index);
        }
    }

    /// <summary>
    /// A summoned character's time is up (GC:10133530). It goes without a death — no blow a team
    /// filter could drop, no killer, line, fallen weapon or corpse: dead and still, unseen, its
    /// TIMEOUT_* effects and sound in its place, and the body removed in a second.
    /// </summary>
    private void TimeOut()
    {
        _timeoutTick = 0;
        if (_melee is { } melee) { MeleeTrail(melee, false); _melee = null; }
        _heldBlows.Clear();
        Core.Flags |= CharacterFlags.Dead | CharacterFlags.Immobile;
        Brain.Died();
        var position = World.WorldMatrix(Index).Translation;
        CreateEffect(_timeoutEffectCenter, Matrix4x4.CreateTranslation(World.Physics.Bounds(Index).Center), Index);
        CreateEffect(_timeoutEffectGround, Matrix4x4.CreateTranslation(position), Index);
        World.PlaySound(position, _timeoutSound);
        State.Opacity = 0;
        State.LifeTick = State.Clock + 20;
    }

    /// <summary>
    /// 0x1011 (GC:10152EE0): a shake of the camera. Its data is the binary form
    /// <see cref="CameraShakeInfo"/> (range, strength, seconds, speed — the range only picks the
    /// targets), or a level's text <c>"strength, seconds, speed"</c> (<c>5;0x1011;$player;0;4, 3, 5</c>
    /// in CSD_08), or nothing: strength 1, 40 ticks, speed 5. Seconds become ticks ×20, truncated. A
    /// shake no stronger than one still running — by strength, then ticks, then the original's
    /// comparison of the start tick with 0.7 of the old ticks — leaves the running one, though its
    /// speed is the new one's (both as the original); a stronger one starts earlier, so that its rise
    /// goes on from the running one's amplitude.
    /// </summary>
    private void Shake(object? data)
    {
        var oldStrength = State.ShakeStrength;
        var oldDuration = State.ShakeDuration;
        var oldStart = State.ShakeStart;
        var now = State.Clock;
        var elapsed = unchecked((uint)(now - oldStart));
        var late = (ulong)(oldDuration * (double)0.7f);
        switch (data)
        {
            case CameraShakeInfo shake:
                State.ShakeStrength = shake.Strength;
                State.ShakeDuration = ShakeTicks(shake.Duration);
                State.ShakeSpeed = shake.Speed;
                break;
            case string { Length: > 0 } text:
                // GetStrSep(",/") three times; a missing field reads as 0.
                var rest = text;
                State.ShakeStrength = ObjectPlacement.ParseFloat(Field(ref rest));
                State.ShakeDuration = ShakeTicks(ObjectPlacement.ParseFloat(Field(ref rest)));
                State.ShakeSpeed = ObjectPlacement.ParseFloat(Field(ref rest));
                break;
            default:
                State.ShakeStrength = 1;
                State.ShakeDuration = 40;
                State.ShakeSpeed = 5;
                break;
        }

        State.ShakeStart = now;
        if (oldDuration == 0 || elapsed >= oldDuration)
        {
            return;
        }

        var strength = State.ShakeStrength;
        var duration = State.ShakeDuration;
        if (strength <= oldStrength
            && (strength != oldStrength || (duration <= oldDuration && (duration != oldDuration || (ulong)(uint)now <= late))))
        {
            State.ShakeStrength = oldStrength;
            State.ShakeDuration = oldDuration;
            State.ShakeStart = oldStart;
            return;
        }

        // The running shake's envelope now, as the client draws it: a rise over 0.2 of its time and
        // a fall over the last 0.7.
        var time = elapsed * 0.05;
        var seconds = oldDuration * 0.05;
        var rise = 0.2f * seconds;
        var fall = 0.7f * seconds;
        var left = seconds - time;
        var fadeIn = time <= 0 ? 0 : time >= rise ? 1 : time / rise;
        var fadeOut = seconds <= 0 ? 1 : left <= 0 ? 0 : left >= fall ? 1 : left / fall;
        var envelope = Math.Min(fadeIn, fadeOut);
        State.ShakeStart = unchecked(now - (int)(uint)(long)(duration * 0.05 * 0.2f * (envelope * oldStrength / strength) * 20.0));

        static uint ShakeTicks(float seconds) => unchecked((uint)(long)(seconds * 20.0));

        static string Field(ref string rest)
        {
            var at = rest.AsSpan().IndexOfAny(',', '/');
            var field = at < 0 ? rest : rest[..at];
            rest = at < 0 ? "" : rest[(at + 1)..];
            return field;
        }
    }

    private void StartStaffShield(RpgWeapon weapon)
    {
        if (StaffShield is var shield and >= 0)
        {
            World.Send(shield, new ObjectMessage(GameMessages.StaffShield, 1, Sender: Index));
            return;
        }

        if (string.IsNullOrEmpty(weapon.Shield) || !SpendMana(weapon.ShieldManaCost))
        {
            return;
        }

        var created = World.Create(weapon.Shield, World.WorldMatrix(Index), Index,
            data: new EffectPassport { Character = Rpg, Weapon = weapon });
        _staffShield = World.Reference(created);
        if (created >= 0)
        {
            World.SetParent(created, Index);
        }

        _staffManaTick = World.Tick + Math.Max(1, weapon.ShieldManaDrawDelay);
        _staffIdleTicks = 0;
        Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, weapon.ShieldReloadTime);
    }

    internal void AiSetHealth(int value)
    {
        Rpg.Attribute("health").Current = value; SyncHealthFromRpg();
        if (value <= 0) { Die(-1, DamageType.None); }
    }
    /// <summary>Damage (10151000): teams, location/type factors, block, pain, push and death.</summary>
    private int Damage(DamageInfo damage, int attacker)
    {
        if (IsWaitingToSpawn || _waitingForPlace || IsDead)
        {
            return 0;
        }

        // GC:10151000: союзное попадание отсекается до ИИ, блока и толчка.
        if (attacker != Index && World[attacker] is CharacterObject ally && _team >= 0 && ally.Team == _team)
        {
            return 0;
        }

        // ReviewV9 G9-1: nor between a summoner and its companions, whatever their teams (−4 in the modes).
        if (attacker != Index && World[attacker] is CharacterObject sider && sider.Camp == Camp)
        {
            return 0;
        }

        var damagedLife = Brain.Lifetime; var damagedWorld = World.WorldNumber;
        Brain.Damage(attacker);
        if (IsDead || IsDestroyed || Brain.Lifetime != damagedLife || World.WorldNumber != damagedWorld || !ReferenceEquals(World[Index], this)) { return 0; }
        var amount = (int)damage.Amount;
        if (attacker == Index)
        {
            // GC:10151000, before the filter: SELFFIRE of the modes does nothing (decisions.md 41).
            amount = 0;
        }

        var location = damage.Location is >= 70 and <= 79 ? 30 : damage.Location;
        if (amount > 0)
        {
            amount = (int)(amount * DamageFactor(location, damage.Type));
            amount = World.Send(ServerWorld.GameObjectIndex,
                new ObjectMessage(GameMessages.DamageFilter, amount, attacker, Index, Data: damage));
        }

        var shield = Rpg.Inventories[1].Equipped;
        var blocked = false;
        if (damage.Location >= 80)
        {
            blocked = shield is not null && TryBlock(shield, damage, attacker, forced: true);
            amount = 0;
        }
        else if (amount > 0 && damage.Point is not null && damage.Type.HasFlag(DamageType.Blockable)
            && shield is { Flags: var flags } && flags.HasFlag(RpgItemFlags.CanBlock))
        {
            blocked = TryBlock(shield, damage, attacker, forced: false);
            if (blocked)
            {
                amount = 0;
            }
            else if (HoldForBlock(shield, damage, attacker, amount))
            {
                return 0;
            }
        }

        return Land(damage, attacker, amount, blocked, damagedLife, damagedWorld);
    }

    // The damage after the block (10151000): the AI's look at it, immunity, health, pain, push, death.
    private int Land(DamageInfo damage, int attacker, int amount, bool blocked, int damagedLife, int damagedWorld)
    {
        Brain.DurzuDamage(attacker, damage.Type);
        Brain.ZuranaDamage(attacker, damage.Type);
        if (IsDestroyed || Brain.Lifetime != damagedLife || World.WorldNumber != damagedWorld || !ReferenceEquals(World[Index], this)) { return 0; }
        if (IsImmune)
        {
            return 0;
        }

        if (amount > 0)
        {
            var health = Rpg.Attribute("health");
            State.ServerImpactTick = World.Tick;
            var before = health.Current;
            health.Current = Math.Max(Math.Max(short.MinValue, Ai.Immortal), health.Current - amount);
            // Remake, coop statistics (decisions.md 50): the health actually lost, not the overkill.
            if (World[ServerWorld.GameObjectIndex] is GameObject { Campaign: not null } statsGame)
            { statsGame.RecordCoopDamage(Index, attacker, Math.Max(0, before) - Math.Max(0, health.Current)); }
            Rpg.Attribute("pain").Current += 100 * amount / Math.Max(1, Rpg.Attribute("maxhealth").Current);
            SyncHealthFromRpg();
            if (World[ServerWorld.GameObjectIndex] is GameObject { DamageIndication: true }
                && (_keyFlags & CharacterKeyFlags.DamageNumbers) != 0 && damage.Point is { } hitPoint
                && (damage.Type & DamageType.Suffocate) == 0)
            {
                World.SendNetMessage(Index, HudData.DamageEvent(World.Tick, amount, hitPoint, State.PlayerNumber >= 0));
            }
            var effect = damage.Effect ?? _damageEffect;
            if (!string.IsNullOrEmpty(effect) && damage.Point is { } point)
            {
                var passport = new EffectPassport { Collision = damage.Collision };
                World.Create(effect, Matrix4x4.CreateTranslation(point), attacker, data: passport);
            }
        }

        if (amount > 0 && damage.Stun > 0 && State.PlayerNumber < 0)
        {
            World.Send(Index, new ObjectMessage(GameMessages.Stun, damage.Stun, Sender: attacker));
        }

        if ((amount > 0 || blocked) && damage.Force is { } painForce && painForce.LengthSquared() > 0)
        {
            var right = Vector3.TransformNormal(Vector3.UnitY, EngineAngles.Matrix(_motion.Look));
            var left = Vector3.Dot(painForce, right) < 0;
            CharacterStep.Replace(State.Clock, ref State,
                (Core.Flags & CharacterFlags.Crouching) != 0 ? left ? 218 : 219 : left ? 234 : 235);
        }

        if (damage.Force is { } force && force.LengthSquared() > 0 && (_keyFlags & CharacterKeyFlags.NonPushable) == 0)
        {
            State.ServerImpactTick = World.Tick;
            if (State.PlayerNumber < 0)
            {
                World.Physics.AddVelocity(Index, force);
            }
            else
            {
                var push = new Vector3(Math.Clamp(force.X, -20, 20), Math.Clamp(force.Y, -20, 20), Math.Clamp(force.Z, -8, 8));
                World.Physics.SetVelocity(Index, Core.Velocity + push);
            }
        }

        if (State.Health <= 0)
        {
            if ((State.Options & CharacterOptions.GiveAll) == 0 || damage.Amount > 2500)
            {
                Die(attacker, damage.Type);
                return 1;
            }

            Rpg.Attribute("health").Current = Rpg.Attribute("maxhealth").Current;
            SyncHealthFromRpg();
        }

        if (amount > 0 && _painPause <= 0)
        {
            PlayDialogue(Rpg.Attribute("pain").Current <= 15 ? CharacterLines.Pain : CharacterLines.PainHard);
            _painPause = 30;
        }

        return amount;
    }

    private float DamageFactor(int location, DamageType types)
    {
        var part = Math.Min(Math.Abs(location % 10), _damageFactors.Length - 1);
        var armour = Math.Min(Math.Abs(location / 10), _protectionFactors.Length - 1);
        var factor = _damageFactors[part][0];
        var protection = 1f;
        var protectedType = false;
        for (var bit = 0; bit < DamageTypes.Names.Length; bit++)
        {
            var type = (DamageType)(1 << bit);
            if ((types & type) == 0)
            {
                continue;
            }

            factor *= _damageFactors[part][bit + 1];
            if (type != DamageType.Blockable)
            {
                protection = MathF.Min(protection, _protectionFactors[armour][bit + 1]);
                protectedType = true;
            }
        }

        return factor * Math.Clamp(1 - (protectedType ? protection : 0), 0, 1);
    }

    private bool TryBlock(RpgItem item, DamageInfo damage, int attacker, bool forced)
    {
        // StaffSecondary пересылает блок посоху: только состояние щита, без угла и wait (100BDCC0).
        if (item.ClassName.Equals("staffsecondary", StringComparison.OrdinalIgnoreCase)
            && Rpg.Inventories[0].Equipped is RpgWeapon staff
            && staff.ClassName.ToLowerInvariant() is "stafffire" or "staffsummon"
            && StaffShield is var active and >= 0)
        {
            World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(staff.SoundShieldImpact));
            World.Send(active, new ObjectMessage(GameMessages.StaffShield, 2, Sender: Index));
            return true;
        }

        if (item is not RpgShield shield)
        {
            return false;
        }

        if (!forced)
        {
            if (Rpg.Attribute("wait").Current != 0 || (Core.Flags & CharacterFlags.Blocking) == 0
                || !Faces(shield, damage))
            {
                return false;
            }
        }

        var animation = (Core.Flags & CharacterFlags.Crouching) != 0
            ? shield.AnimationBlockCrouching
            : shield.AnimationBlockStanding;
        if (!string.IsNullOrEmpty(animation))
        {
            SetFullBody(AnimationReferences.Parse(World.Resources, animation));
        }

        Rpg.Attribute("wait").Current = shield.BlockStunDuration;
        // GC:100CC170: SOUND_BLOCK and the sparks at the blow's point.
        World.PlaySound(damage.Point ?? World.WorldMatrix(Index).Translation, World.SoundNumber(shield.SoundBlock));
        // GC:100CC170: the block's sparks at the blow's point (ClientDebris 'A'); a staff's block
        // above sends none. Р15 row 11: the client makes only the sparks, not the original's empty
        // second object.
        ClientDebrisEvents.Block(World, damage.Point ?? World.WorldMatrix(Index).Translation);
        if (attacker >= 0 && World[attacker] is not null)
        {
            World.Send(attacker, new ObjectMessage(GameMessages.Stun, shield.BlockStunAttackerDuration, Sender: Index));
        }

        return true;
    }

    // Whether the blow comes from within the shield's area in front of the look (GC:100CC170).
    private bool Faces(RpgShield shield, DamageInfo damage)
    {
        if (damage.Direction is not { } direction)
        {
            return false;
        }

        var forward = Vector3.TransformNormal(Vector3.UnitX, EngineAngles.Matrix(_motion.Look));
        forward.Z = direction.Z = 0;
        return Vector3.Dot(EngineAngles.Normalize(forward), EngineAngles.Normalize(direction)) > shield.BlockCosine;
    }

    // A blockable blow held for the defender's block: what the damage path had found by the block, the
    // attacker, the tick it came on and the tick it lands on at the latest.
    private sealed record HeldBlow(DamageInfo Damage, ObjectReference Attacker, int Amount, int Tick, int Deadline);

    /// <summary>
    /// Ticks a held blow waits past the lag the defender's client shows with: the trip of its block's
    /// record to the server and a frame (docs/decisions.md, «Выбрано пользователем» 20).
    /// </summary>
    public const int BlockHoldMargin = 2;

    /// <summary>
    /// Ticks a held blow waits at most, whatever lag the client claims: 0.6 s, a round trip of about
    /// 250 ms. A block that reaches the server later is refused, as the original refuses every late one.
    /// </summary>
    public const int BlockHoldLimit = 12;

    // Blows held at once at most; more land at once.
    private const int MaxHeldBlows = 8;

    private readonly List<HeldBlow> _heldBlows = [];

    /// <summary>
    /// The server tick the player's client last said it shows (<see cref="ControlCommands.ShownTick"/>),
    /// −1 before it said one; it never goes back and never passes the server's.
    /// </summary>
    public int ShownTick { get; private set; } = -1;

    // The block in the defender's favour (docs/decisions.md, «Выбрано пользователем» 20; archive #2): a
    // client's player shows the server's ticks late, and the record that raises its shield reaches the
    // server later still, so the original refuses a block the player raised before the blow showed on
    // its screen. A blockable blow on a player with a shield that can block, facing it, without the
    // block up and without a wait is held while the client has not shown its tick: it is tried on the
    // shield as soon as a record the client made before seeing it raises the block, and lands when the
    // client says it shows the tick, or after the lag it claims plus BlockHoldMargin — at most
    // BlockHoldLimit ticks. A blow the original blocks is blocked at once, as there; one on an NPC or a
    // client without stamps lands at once. Moving targets get no such favour: the server has no
    // history of bodies (no rewind).
    private bool HoldForBlock(RpgItem shield, DamageInfo damage, int attacker, int amount)
    {
        if (shield is not RpgShield shieldItem || ShownTick < 0 || ShownTick >= World.Tick || _heldBlows.Count >= MaxHeldBlows
            || (Core.Flags & CharacterFlags.Blocking) != 0 || Rpg.Attribute("wait").Current != 0 || !Faces(shieldItem, damage)
            || IsAiControlled || World.PlayerOfObject(Index) is not { Client: >= 0 })
        {
            return false;
        }

        var wait = Math.Min(World.Tick - ShownTick + BlockHoldMargin, BlockHoldLimit);
        _heldBlows.Add(new HeldBlow(damage, attacker >= 0 ? World.Reference(attacker) : ObjectReference.None, amount, World.Tick, World.Tick + wait));
        return true;
    }

    // A ShownTick command of the client's records: the tick from its low 24 bits, the latest one not
    // past the server's. The blows it shows are settled first — by the block the records before it
    // left — then the tick goes forward.
    private void TakeShownTick(in ControlRecord record)
    {
        if (record.Size < 4)
        {
            return;
        }

        var low = record[1] | (record[2] << 8) | (record[3] << 16);
        var tick = World.Tick - ((World.Tick - low) & 0xFFFFFF);
        if (tick <= ShownTick)
        {
            return;
        }

        SettleHeldBlows(tick);
        ShownTick = tick;
    }

    /// <summary>
    /// Settles the held blows that are due: with the block up every one is tried on the shield — the
    /// records that raised it were made before the client showed the blow —; without it one lands when
    /// its wait ran out. The character's records and the game's tick call it, so a client that stops
    /// sending does not keep a blow off.
    /// </summary>
    internal void SettleHeldBlows() => SettleHeldBlows(ShownTick);

    // The same, and a blow lands without the block once the client shows its tick.
    private void SettleHeldBlows(int shown)
    {
        for (var i = 0; i < _heldBlows.Count;)
        {
            var held = _heldBlows[i];
            var blocking = (Core.Flags & CharacterFlags.Blocking) != 0;
            if (!blocking && held.Tick > shown && World.Tick < held.Deadline)
            {
                i++;
                continue;
            }

            _heldBlows.RemoveAt(i);
            Settle(held, blocking);
        }
    }

    private void Settle(HeldBlow held, bool blocking)
    {
        if (IsWaitingToSpawn || _waitingForPlace || IsDead)
        {
            return;
        }

        var attacker = World.Resolve(held.Attacker);
        var life = Brain.Lifetime;
        var world = World.WorldNumber;
        if (blocking && Rpg.Inventories[1].Equipped is { } shield && TryBlock(shield, held.Damage, attacker, forced: false))
        {
            Land(held.Damage, attacker, 0, blocked: true, life, world);
            return;
        }

        var dealt = Land(held.Damage, attacker, held.Amount, blocked: false, life, world);
        held.Damage.Landed?.Invoke(dealt);
    }

    private static float[][] FactorTable(int rows, float value, float? suffocate = null)
    {
        var table = Enumerable.Range(0, rows).Select(_ => Enumerable.Repeat(value, DamageTypes.Names.Length + 1).ToArray()).ToArray();
        if (suffocate is { } special)
        {
            foreach (var row in table)
            {
                row[1 + BitOperations.TrailingZeroCount((uint)DamageType.Suffocate)] = special;
            }
        }

        return table;
    }

    private static int FactorIndex(string name, string[] names) =>
        Array.FindIndex(names, candidate => candidate.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static void ReadFactor(string value, float[] row, bool readBase)
    {
        var fields = value.Split(',');
        if (readBase && fields.Length > 0 && TryFloat(fields[0], out var basis))
        {
            row[0] = basis;
        }

        for (var i = 1; i < fields.Length; i++)
        {
            var field = fields[i].Trim();
            var equals = field.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                continue;
            }

            var number = field[(equals + 1)..].Trim();
            if (!number.Contains('.', StringComparison.Ordinal) && i + 1 < fields.Length
                && !fields[i + 1].Contains('=', StringComparison.Ordinal) && TryFloat(fields[i + 1], out _))
            {
                number += "." + fields[++i].Trim();
            }

            if (!TryFloat(number, out var factor))
            {
                continue;
            }

            foreach (var type in field[..equals].Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (type.Equals("All", StringComparison.OrdinalIgnoreCase))
                {
                    row.AsSpan(1).Fill(factor);
                    continue;
                }

                var bit = FactorIndex(type, [.. DamageTypes.Names]);
                if (bit >= 0)
                {
                    row[bit + 1] = factor;
                }
            }
        }

        static bool TryFloat(string text, out float result) =>
            float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }

    private void SyncHealthFromRpg()
    {
        State.MaxHealth = (short)Math.Clamp(Rpg.Attribute("maxhealth").Current, short.MinValue, short.MaxValue);
        State.Health = (short)Math.Clamp(Rpg.Attribute("health").Current, short.MinValue, short.MaxValue);
        State.MaxMana = (short)Math.Clamp(Rpg.Attribute("maxmana").Current, short.MinValue, short.MaxValue);
        State.Mana = (short)Math.Clamp(Rpg.Attribute("mana").Current, short.MinValue, short.MaxValue);
        SyncLoadedArrows();
        SyncHud();
    }

}
