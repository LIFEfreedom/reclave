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
    private RpgWeapon? _heldWeapon;
    private int _bowAnimation, _bowAnimationEnd = -1;
    private enum BowStage : byte { None, Reload, RaiseCharge, ChargeLoop, ReleaseReload }
    private BowStage _bowStage;
    private bool _summonCompanion;
    private int _weaponStarted;
    private RpgWeapon? _pendingWeapon;
    private bool _weaponAfterReload;
    private int _weaponFireTick = -1;
    private float _weaponFraction = 1;
    private ObjectReference _aimTarget = ObjectReference.None;
    private int? _aimHitCode;
    private float _maxTargetingDistance = 20000;
    private int _staffManaTick;
    private int _staffIdleTicks;
    private float _darkZoneTime;
    private readonly List<(ObjectReference Reference, RpgWeapon Weapon)> _companions = [];
    // The equipped weapon and shield (100CEF30 and 1014B050): their model, attachment, animation
    // sounds and the weapon's stance group. Later selections call this again after the switch.
    internal void ResetCampaignEquipment()
    {
        foreach (var item in Rpg.Inventories.SelectMany(i => i.Items).ToArray())
        { if (!item.Name.Equals("use_generic", StringComparison.OrdinalIgnoreCase)) { Rpg.RemoveItem(item); } }
        Equip();
    }

    internal void FinishCampaignEquipment()
    {
        if (Rpg.Inventories[0].Items.Count == 0 && RpgFactory.Create("unarmed") is RpgItem unarmed) { Rpg.GiveItem(unarmed); }
        Rpg.FinishInventory(); Equip(); CharacterStep.UpdateItemStance(ref Core, State);
    }

    private void Equip()
    {
        var weapon = Rpg.Inventories[0].Equipped;
        // На время питья (стадии 2–3) в руке бутылка, а не экипированный предмет второй руки.
        var secondary = _potionStage >= 2 && _potionUse is not null ? _potionUse : Rpg.Inventories[1].Equipped;
        State.WeaponModels = 0; State.ShieldModel = 0;
        State.WeaponLight = weapon?.Light ?? 0;
        State.ShieldLight = secondary?.Light ?? 0;
        State.WeaponNode = State.WeaponPoint = State.ShieldNode = State.ShieldPoint = 0;
        State.WeaponTurnsY = State.WeaponTurnsZ = State.ShieldTurnsY = State.ShieldTurnsZ = 0;
        State.WeaponSound1 = State.WeaponSound2 = State.WeaponSound3 = State.WeaponSound4 = 0;
        State.ShieldSound1 = State.ShieldSound2 = State.ShieldSound3 = State.ShieldSound4 = 0;
        (State.WeaponAttachModel0, State.WeaponAttachModel1, State.WeaponAttachModel2) = (0, 0, 0);
        (State.WeaponAttachPoint0, State.WeaponAttachPoint1, State.WeaponAttachPoint2) = (0, 0, 0);
        (State.ShieldAttachModel0, State.ShieldAttachModel1, State.ShieldAttachModel2) = (0, 0, 0);
        (State.ShieldAttachPoint0, State.ShieldAttachPoint1, State.ShieldAttachPoint2) = (0, 0, 0);
        State.WeaponFlags = 0;
        State.ShieldFlags = 0;
        State.AnimationTimeScale = 1;
        State.SniperMode = weapon is RpgWeapon ranged
            && ranged.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
            && AmmoFor(ranged)?.ClassName.Equals("sniperammo", StringComparison.OrdinalIgnoreCase) == true;
        State.SniperZoom1 = State.SniperMode ? ((RpgWeapon)weapon!).Zoom1 : 1;
        State.SniperZoom2 = State.SniperMode ? ((RpgWeapon)weapon!).Zoom2 : 1;
        if (weapon is RpgWeapon bow && bow.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase))
        {
            bow.UseBowMode(State.SniperMode);
        }
        if (!State.SniperMode)
        {
            State.Zoom = 1;
            State.NoForward = 0;
        }

        // A MODEL with ':' is a procedural model (CTM:), which the client draws as the original's
        // cd+1860 slot 0 did; it is not dropped any more.
        var group = 0;
        if (weapon is { Model.Length: > 0 })
        {
            (State.WeaponModel, State.WeaponNode, State.WeaponPoint, State.WeaponTurnsY, State.WeaponTurnsZ) = Held(weapon);
            ((State.WeaponAttachModel0, State.WeaponAttachPoint0), (State.WeaponAttachModel1, State.WeaponAttachPoint1),
                (State.WeaponAttachModel2, State.WeaponAttachPoint2)) = AttachModels(weapon);
            State.WeaponFlags = (byte)weapon.Flags;
            (State.WeaponSound1, State.WeaponSound2, State.WeaponSound3, State.WeaponSound4) = Sounds(weapon);
            State.AnimationTimeScale = weapon.AnimationTimeScale;
            group = Math.Max(0, AnimationReferences.Parse(World.Resources, weapon.AnimationStance));
        }

        // Во второй руке бывает и обычный предмет: факел несёт модель огня и источник света.
        if (secondary is { Model.Length: > 0 })
        {
            (State.ShieldModel, State.ShieldNode, State.ShieldPoint, State.ShieldTurnsY, State.ShieldTurnsZ) = Held(secondary);
            ((State.ShieldAttachModel0, State.ShieldAttachPoint0), (State.ShieldAttachModel1, State.ShieldAttachPoint1),
                (State.ShieldAttachModel2, State.ShieldAttachPoint2)) = AttachModels(secondary);
            (State.ShieldSound1, State.ShieldSound2, State.ShieldSound3, State.ShieldSound4) = Sounds(secondary);
        }

        if (secondary is not null)
        {
            State.ShieldFlags = (byte)secondary.Flags;
        }

        Core.Anim0 = unchecked((short)((Core.Anim0 & 0xF) | ((group & 0xFFF) << 4)));
        if (!IsDead && weapon is RpgWeapon equippedBow && equippedBow.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
            && AmmoFor(equippedBow) is { Loaded: 0, NumItems: > 0 } arrows)
        { ReloadBow(equippedBow, arrows); }
        SyncLoadedArrows();
    }

    // An item in hand as clients draw it (100D4510): MODEL, ATTACHROTTRACK, ATTACHPOINT, ATTACHANGLES.
    private (ushort Model, byte Node, byte Point, float TurnsY, float TurnsZ) Held(RpgItem item) =>
        ((ushort)World.Resources.Model(item.Model!), (byte)item.AttachRotationTrack, (byte)item.AttachPoint,
            item.AttachAngles.Y, item.AttachAngles.Z);

    // An item's ATTACHMODEL0…2 as world resources with their points (255 — none), as 10132340 sends them.
    private ((ushort, byte), (ushort, byte), (ushort, byte)) AttachModels(RpgItem item)
    {
        (ushort, byte) Slot(ItemAttachModel attach) => attach.Model is { Length: > 0 } model
            ? ((ushort)World.Resources.Model(model), unchecked((byte)attach.Point))
            : ((ushort)0, (byte)0);
        return (Slot(item.AttachModels[0]), Slot(item.AttachModels[1]), Slot(item.AttachModels[2]));
    }

    // An item's SOUND_ANIM1…4 (100D4510) as world sounds, for its animations' events.
    private (ushort, ushort, ushort, ushort) Sounds(RpgItem item)
    {
        ushort Sound(string? name) => (ushort)World.SoundNumber(name);
        return (Sound(item.SoundAnimation1), Sound(item.SoundAnimation2), Sound(item.SoundAnimation3), Sound(item.SoundAnimation4));
    }

    // A half size of the box: the key's number cut to a byte (10147860).
    private static byte KeyByte(string value) => unchecked((byte)(long)ObjectPlacement.ParseFloat(value));

    private void ActivateWeapon(RpgWeapon weapon)
    {
        var kind = weapon.ClassName.ToLowerInvariant();
        if (kind == "bow" && (_bowStage == BowStage.Reload || !PrepareAmmo(weapon, out _)))
        { Rpg.DeactivateEquipped(0); return; }
        _summonCompanion = false;
        var sniperCharge = kind == "bow" && State.SniperMode && BowAnimation(weapon, "RAISECHARGE") is not null;
        if (kind == "bow" && (!State.SniperMode || sniperCharge)
            || kind is "thresholdsummon" or "releasesummon" || kind == "staffsummon" && StaffShield < 0)
        {
            _heldWeapon = weapon;
            _weaponStarted = World.Tick;
            if (kind == "bow")
            {
                if (!State.SniperMode)
                {
                    PlayBowAnimation(weapon, "CHARGE");
                    World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(weapon.BowSound("CHARGE")));
                }
            }
            return;
        }

        if (kind is "targetsummon" or "spheredamage")
        {
            return;
        }

        var delay = kind is "stafffire" or "staffsummon" && StaffShield >= 0
            ? weapon.ShockwaveDelay : weapon.SummonDelay;
        QueueWeapon(weapon, 1, delay);
    }

    private void ReleaseWeapon()
    {
        if (_heldWeapon is not { } weapon)
        {
            return;
        }

        // CSniperBow: короткое нажатие во время подъёма сохраняет запрос до конца анимации.
        if (weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase) && State.SniperMode) { return; }

        _heldWeapon = null;
        var held = Math.Max(0, World.Tick - _weaponStarted);
        var kind = weapon.ClassName.ToLowerInvariant();
        var fraction = 1f;
        var delay = weapon.SummonDelay;
        if (kind == "thresholdsummon")
        {
            var longThrow = held >= weapon.LongThrowThreshold;
            fraction = longThrow ? 1 : 0;
            delay = longThrow ? weapon.SummonDelay : weapon.QuickSummonDelay;
        }
        else if (kind == "bow")
        {
            if (held > weapon.QuickShotReleaseTime && (held < weapon.ChargeStart || held > weapon.ChargeEnd))
            {
                SetFullBody(0);
                _bowAnimationEnd = -1;
                return;
            }

            fraction = held <= weapon.QuickShotReleaseTime ? weapon.QuickShotFraction
                : Math.Clamp((held - weapon.ChargeStart) / (float)Math.Max(1, weapon.ChargeHold - weapon.ChargeStart), 0, 1);
        }
        else if (kind == "releasesummon")
        {
            fraction = held <= weapon.ChargeStart ? 0.2f
                : Math.Clamp((held - weapon.ChargeStart) / (float)Math.Max(1, weapon.ChargeEnd - weapon.ChargeStart), 0, 1);
        }

        if (kind == "staffsummon" && StaffShield >= 0)
        {
            delay = weapon.ShockwaveDelay;
        }

        var queued = QueueWeapon(weapon, fraction, delay);
        if (kind == "bow" && queued)
        {
            PlayBowAnimation(weapon, "RELEASE", finite: true);
            World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(weapon.BowSound("RELEASE")));
        }
    }

    private void ActivateSecondary(RpgAmmo ammo, bool direct)
    {
        if (Rpg.Inventories[0].Equipped is not RpgWeapon weapon)
        {
            return;
        }

        if (weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
            && ammo.ClassName.Equals("burstammo", StringComparison.OrdinalIgnoreCase))
        {
            if (ammo.Loaded < weapon.MaximumLoadedArrows) { ReloadBow(weapon, ammo); }

            return;
        }

        if (weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
            && ammo.ClassName.Equals("sniperammo", StringComparison.OrdinalIgnoreCase))
        {
            State.SniperMode = true;
            if (direct) { CharacterStep.CycleSniperZoom(ref State); }
            return;
        }

        if (weapon.ClassName.ToLowerInvariant() is "stafffire" or "staffsummon"
            && ammo.ClassName.Equals("staffsecondary", StringComparison.OrdinalIgnoreCase))
        {
            StartStaffShield(weapon);
        }
    }

    private void ReleaseSecondary()
    {
        if (StaffShield is var shield and >= 0)
        {
            World.Send(shield, new ObjectMessage(GameMessages.StaffShield, 0, Sender: Index));
        }

        _staffShield = ObjectReference.None;
    }

    private bool QueueWeapon(RpgWeapon weapon, float fraction, int delay)
    {
        // GC:100C8140: повторное нажатие не начинает заново уже идущую задержку Summon.
        if (ReferenceEquals(_pendingWeapon, weapon)) { return true; }
        if (weapon.Flags.HasFlag(RpgItemFlags.NeedAmmo) && World.Tick < State.HudReloadUntil)
        { Rpg.DeactivateEquipped(0); return false; }
        if (!PrepareAmmo(weapon, out var reloadDelay))
        {
            Rpg.DeactivateEquipped(0);
            return false;
        }

        _pendingWeapon = weapon;
        _weaponFraction = Math.Clamp(fraction, 0, 1);
        var countdown = Math.Max(delay, reloadDelay);
        _weaponFireTick = World.Tick + countdown;
        _weaponAfterReload = reloadDelay > 0;
        // ReviewV3 G-9: Summon оригинала ставит wait на весь отсчёт (100C8400 → 100C8140:
        // анимация атаки, wait, отсчёт задержки). Запрос смены принимается сразу,
        // а завершается она на wait == 0 в Rpg.Tick. Выстрел с задержкой > 0 стреляет из
        // FirePendingWeapon в Refresh (CharacterObject.cs, до Rpg.Tick), поэтому не бывает
        // устаревшим и не блокирует новую смену; в TickWeapons стреляют только выстрелы,
        // поставленные в очередь в этом же такте (ReviewV5 #262, G5-1; ReviewV6 #285, G6-1).
        Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, countdown);
        if (!_weaponAfterReload) { PlayItemAnimation(weapon.AnimationAttack); }
        return true;
    }

    // GC:100CE5E0: the pending shot belongs to the inventory tick, which runs before the wait
    // decrement and the switch at wait == 0. A removed weapon never fires nor spends ammo.
    private void FirePendingWeapon()
    {
        if (_pendingWeapon is not { } weapon || World.Tick < _weaponFireTick)
        {
            return;
        }

        _pendingWeapon = null;
        _weaponFireTick = -1;
        if (ReferenceEquals(weapon, Rpg.Inventories[0].Equipped))
        {
            if (_weaponAfterReload) { PlayItemAnimation(weapon.AnimationAttack); }
            FireWeapon(weapon, _weaponFraction);
        }
        else if (_heldWeapon is not null && !ReferenceEquals(_heldWeapon, Rpg.Inventories[0].Equipped))
        {
            _heldWeapon = null;
        }

        _weaponAfterReload = false;
    }

    private void TickWeapons()
    {
        if (_bowAnimationEnd >= 0 && World.Tick >= _bowAnimationEnd)
        {
            if (Core.Anim2 == _bowAnimation) { SetFullBody(0); }
            _bowAnimationEnd = -1;
            if (_bowStage == BowStage.ReleaseReload && Rpg.Inventories[0].Equipped is RpgWeapon released
                && AmmoFor(released) is { Loaded: 0 } reloadArrows)
            { reloadArrows.Load(1); }
            if (_bowStage == BowStage.RaiseCharge && Rpg.Inventories[0].Equipped is RpgWeapon readyBow)
            {
                _bowStage = BowStage.ChargeLoop;
                PlayBowAnimation(readyBow, "CHARGELOOP");
            }
            else { _bowStage = BowStage.None; }
        }
        if (_heldWeapon is { } bow && bow.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase) && State.SniperMode)
        {
            // GC:100BC9E0/100BCDA0: таймер стадии конечен даже при HoldEnd у исходной позы.
            if (_bowStage == BowStage.ChargeLoop)
            {
                _heldWeapon = null;
                if (QueueWeapon(bow, 1, bow.SummonDelay))
                {
                    _bowStage = BowStage.None;
                    var reload = AmmoFor(bow) is { NumItems: > 0 } && BowAnimation(bow, "RELEASELOWERRELOAD") is not null;
                    PlayBowAnimation(bow, reload ? "RELEASELOWERRELOAD" : "RELEASELOWER", finite: true);
                    if (reload) { _bowStage = BowStage.ReleaseReload; }
                    World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(bow.BowSound("RELEASE")));
                }
            }
        }
        if (_heldWeapon is { } held && held.ClassName.Equals("staffsummon", StringComparison.OrdinalIgnoreCase)
            && World.Tick - _weaponStarted >= held.SummonThreshold)
        {
            _heldWeapon = null;
            _summonCompanion = true;
            QueueWeapon(held, 1, held.SummonDelayTicks);
        }

        // ReviewV5 #262 (G5-1): the pending shot fires here - after the bow/staff handling,
        // before the auto-reload checks - matching the original order. Shots queued earlier
        // this tick (UseItems, bow release, staff summon) still fire on the same tick; the queue
        // is nulled first, so a shot fires exactly once.
        FirePendingWeapon();

        if (_pendingWeapon is null && (_heldWeapon is null || State.SniperMode) && _bowAnimationEnd < 0
            && Rpg.Inventories[0].Equipped is RpgWeapon idleBow && idleBow.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
            && ReferenceEquals(Rpg.Inventories[0].Selected, idleBow) && AmmoFor(idleBow) is { } arrows
            && ReferenceEquals(Rpg.Inventories[1].Selected, arrows))
        {
            if (arrows.Loaded == 0 && arrows.NumItems > 0) { ReloadBow(idleBow, arrows); }
            else if (State.SniperMode && arrows.Loaded > 0 && _bowStage == BowStage.None)
            {
                _bowStage = BowStage.RaiseCharge;
                PlayBowAnimation(idleBow, "RAISECHARGE", finite: true);
                World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(idleBow.BowSound("CHARGE")));
            }
        }

        if (_pendingWeapon is null && _heldWeapon is null && Rpg.Inventories[0].Equipped is RpgWeapon equipped
            && equipped.Flags.HasFlag(RpgItemFlags.AutoReload) && AmmoFor(equipped) is { Loaded: 0, NumItems: > 0 } ammo)
        {
            var capacity = MagazineCapacity(equipped, ammo);
            if (capacity > 0 && ammo.Load(capacity))
            {
                StartMagazineReload(equipped);
            }
        }

    }

    private int StartMagazineReload(RpgWeapon weapon)
    {
        var delay = Math.Max(1, weapon.ReloadTime);
        var animation = AnimationReferences.Parse(World.Resources, weapon.AnimationReload);
        if (Animations.Find(animation) is { } sequence)
        {
            // Выстрел разрешён только после последнего кадра, включая RELOADTIME=anim.
            delay = Math.Max(delay, (int)MathF.Ceiling(sequence.Duration * TickTime.PerSecond / Math.Max(.01f, State.AnimationTimeScale)));
        }
        State.HudReloadUntil = World.Tick + delay;
        Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, delay);
        World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(weapon.SoundReload));
        PlayItemAnimation(weapon.AnimationReload);
        return delay;
    }

    private void ReloadBow(RpgWeapon bow, RpgAmmo arrows)
    {
        if (!arrows.Load(arrows.Loaded + 1)) { return; }
        PlayBowAnimation(bow, "RELOAD", finite: true);
        var delay = Math.Max(bow.ReloadTime, BowAnimationTicks(bow, "RELOAD"));
        _bowStage = delay > 0 ? BowStage.Reload : BowStage.None;
        _bowAnimationEnd = World.Tick + delay;
        State.HudReloadUntil = World.Tick + Math.Max(1, delay);
        Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, Math.Max(1, delay));
        World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(bow.BowSound("RELOAD")));
    }

    private void FireWeapon(RpgWeapon weapon, float fraction)
    {
        var kind = weapon.ClassName.ToLowerInvariant();
        if (kind == "releasesummon")
        {
            return;
        }

        _staffIdleTicks = 0;
        if (kind == "stafffire")
        {
            FireStaff(weapon);
            return;
        }

        if (kind == "staffsummon")
        {
            if (_summonCompanion)
            {
                FireCompanion(weapon);
            }
            else
            {
                FireStaff(weapon);
            }

            _summonCompanion = false;
            return;
        }

        if (kind == "multiraysummon")
        {
            FireRays(weapon);
            return;
        }

        if (kind == "spheredamage")
        {
            return;
        }

        var ammo = AmmoFor(weapon);
        var shots = kind == "multispreadsummon"
? Math.Max(1, weapon.MinimumProjectiles + World.Random(Math.Max(1, weapon.MaximumProjectiles - weapon.MinimumProjectiles + 1)))
            : kind == "bow" && ammo?.ClassName.Equals("burstammo", StringComparison.OrdinalIgnoreCase) == true
                ? Math.Max(1, ammo.Loaded)
                : 1;
        if (kind == "bow")
        {
            FireBow(weapon, ammo, shots, fraction);
            return;
        }

        if (!ConsumeAmmo(weapon))
        {
            return;
        }

        for (var i = 0; i < shots; i++)
        {
            var heading = kind == "multispreadsummon" ? RandomSigned() * weapon.HeadingSpread * 0.5f : 0;
            var pitch = kind == "multispreadsummon" ? (float)World.RandomFraction() * weapon.PitchSpread * 0.5f : 0;
            SpawnProjectile(weapon, fraction, heading, pitch);
        }

        FinishWeaponUse(weapon);
    }

    private void FireBow(RpgWeapon weapon, RpgAmmo? ammo, int shots, float fraction)
    {
        if (ammo?.ClassName.Equals("sniperammo", StringComparison.OrdinalIgnoreCase) == true)
        {
            if (ConsumeAmmo(weapon))
            {
                SpawnProjectile(weapon, 1);
                FinishWeaponUse(weapon);
            }

            return;
        }

        for (var i = 0; i < shots; i++)
        {
            if (!ConsumeAmmo(weapon))
            {
                break;
            }

            var column = shots <= 1 ? 0 : (i / (float)(shots - 1)) - 0.5f;
            // GC:100BB670: смещения вдоль осей прицела, не углы; одна стрела без разброса.
            var heading = weapon.XOffset;
            var pitch = weapon.YOffset;
            if (shots > 1)
            {
                var random = RandomSigned();
                heading += (((column - random) * weapon.SpreadUnity) + random) * weapon.XSpread;
                pitch += RandomSigned() * (1 - weapon.SpreadUnity) * weapon.YSpread;
            }

            var speed = Math.Clamp(fraction + ((float)World.RandomFraction() * weapon.VelocitySpread), 0, 1);
            SpawnProjectile(weapon, speed, heading, pitch, column * weapon.ColumnSpread, linearSpread: true);
        }

        FinishWeaponUse(weapon);
    }

    private void SpawnProjectile(RpgWeapon weapon, float fraction, float heading = 0, float pitch = 0,
        float lateral = 0, string? template = null, RpgItem? skillItem = null, int? damage = null, DamageType? damageType = null,
        bool linearSpread = false)
    {
        template ??= AmmoFor(weapon)?.Spawn ?? weapon.Spawn;
        if (string.IsNullOrEmpty(template))
        {
            return;
        }

        var aim = AimMatrix();
        var forward = new Vector3(aim.M11, aim.M12, aim.M13);
        var right = new Vector3(aim.M21, aim.M22, aim.M23);
        var up = new Vector3(aim.M31, aim.M32, aim.M33);
        var direction = Vector3.Normalize(forward
            + (right * (linearSpread ? heading : MathF.Tan(heading * MathF.Tau)))
            + (up * (linearSpread ? pitch : MathF.Tan(pitch * MathF.Tau))));
        var origin = aim.Translation + (forward * weapon.StartOffset) + (right * lateral);
        var matrix = EffectMatrix(origin, direction);
        var bonus = weapon.Flags.HasFlag(RpgItemFlags.AutoAim) && State.AimLock >= 2 ? 1.2f : 1;
        var passport = new EffectPassport
        {
            Character = Rpg,
            Weapon = skillItem ?? weapon,
            WeaponDamage = (int)((damage ?? weapon.Damage) * bonus),
            WeaponDamageType = damageType ?? weapon.DamageType,
            DamageEffect = weapon.DamageEffect,
            Fraction = fraction,
            SpeedMode = weapon.ClassName.ToLowerInvariant() is "thresholdsummon" or "releasesummon"
                || weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
                && AmmoFor(weapon)?.ClassName.Equals("sniperammo", StringComparison.OrdinalIgnoreCase) != true ? 2 : 0,
            Target = _aimTarget,
            MuzzleWeapon = weapon,
        };
        World.Create(template, matrix, Index, data: passport);
    }

    private void FireRays(RpgWeapon weapon)
    {
        if (!ConsumeAmmo(weapon))
        {
            return;
        }

        for (var i = 0; i < weapon.Chunks; i++)
        {
            var aim = AimMatrix();
            var forward = new Vector3(aim.M11, aim.M12, aim.M13);
            var right = new Vector3(aim.M21, aim.M22, aim.M23);
            var up = new Vector3(aim.M31, aim.M32, aim.M33);
            var direction = Vector3.Normalize(forward + (right * RandomSigned() * weapon.Scatter)
                + (up * RandomSigned() * weapon.Scatter));
            var hit = CollisionInfo.Create() with { TraceMode = 2 };
            var end = aim.Translation + (direction * weapon.Range);
            if (World.Physics.IntersectLine(aim.Translation, end, CollisionFlags.Projectile,
                    CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject | CollisionFlags.Character,
                    (MediumFlags)0x0B, Index, true, ref hit) && hit.IsHit)
            {
                end = hit.Point;
                var skill = weapon.Skill == "-1" ? 255 : Rpg.Skill(weapon.Skill);
                var amount = (int)((long)weapon.Damage * skill / 255);
                World.Send(hit.Object, new ObjectMessage(GameMessages.Damage, Sender: Index,
                    Data: new DamageInfo((ushort)Math.Clamp(amount, 0, ushort.MaxValue), weapon.DamageType, hit.HitCode)
                    { Point = hit.Point, Direction = -direction, Force = direction * weapon.RangedImpactForce,
                        Effect = weapon.DamageEffect, Collision = hit }));
            }

            // GC100C66F0: S2 каждого луча от матрицы прицела до попадания или конца дальности.
            World.PlaySound(aim.Translation, World.SoundNumber(weapon.SoundLrp), mode: 2,
                direction: end - aim.Translation);
            if (!string.IsNullOrEmpty(weapon.Spawn))
            {
                World.Create(weapon.Spawn, EffectMatrix(end, -direction), Index);
            }
        }

        FinishWeaponUse(weapon);
    }

    private void FireSphere(RpgWeapon weapon)
    {
        // GC:100C7420: один контакт коробкой HITRADIUS; wait только после положительного урона.
        if (Rpg.Attribute("wait").Current != 0) { return; }
        var matrix = World.WorldMatrix(Index);
        var state = PhysicsState.Default;
        state.SetPrimitive(PrimitiveType.Box, new(weapon.SphereRadius));
        state.Collision = CollisionFlags.Projectile;
        state.Intersection = (CollisionFlags)0x27;
        var hit = CollisionInfo.Create() with { TraceMode = 2 };
        if (!World.Physics.IntersectState(-1, state, matrix, matrix, Index, ref hit) || !hit.IsHit) { return; }
        var skill = weapon.Skill == "-1" ? 255 : Rpg.Skill(weapon.Skill);
        var amount = (int)((long)weapon.Damage * skill / 255);
        var forward = new Vector3(matrix.M11, matrix.M12, matrix.M13);
        var damaged = World.Send(hit.Object, new ObjectMessage(GameMessages.Damage, Sender: Index,
            Data: new DamageInfo((ushort)Math.Clamp(amount, 0, ushort.MaxValue), weapon.DamageType, hit.HitCode)
            { Point = matrix.Translation, Effect = weapon.DamageEffect, Force = forward * weapon.SphereForce, Collision = hit }));
        if (damaged > 0) { FinishWeaponUse(weapon); Brain.WraithContact(); }
    }

    private void FireStaff(RpgWeapon weapon)
    {
        if (StaffShield >= 0 && !string.IsNullOrEmpty(weapon.Shockwave))
        {
            if (!SpendMana(weapon.ShockwaveManaCost))
            {
                return;
            }

            SpawnProjectile(weapon, 1, template: weapon.Shockwave, damage: weapon.ShockwaveDamage, damageType: weapon.ShockwaveDamageType);
            // GC:100C0720; Р15 row 8: the key's shake, not the defaults.
            World.Send(Index, new ObjectMessage(GameMessages.CameraShake, Data: weapon.ShockwaveShake));
            _stunTicks = Math.Max(_stunTicks, weapon.ShockwaveStallTime);
            Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, weapon.ShockwaveReloadTime);
        }
        else
        {
            if (!SpendMana(weapon.AttackManaCost))
            {
                return;
            }

            SpawnProjectile(weapon, 1, template: weapon.Attack ?? weapon.Spawn,
                skillItem: Rpg.Inventories[1].Items.FirstOrDefault(item => item.ClassName.Equals("staffsecondary", StringComparison.OrdinalIgnoreCase)),
                damage: weapon.AttackDamage, damageType: weapon.AttackDamageType);
            if (!string.IsNullOrEmpty(weapon.AttackEffect))
            {
                World.Create(weapon.AttackEffect, AimMatrix(), Index);
            }

            // GC:100C01D0; Р15 row 8: the key's shake, not the defaults.
            World.Send(Index, new ObjectMessage(GameMessages.CameraShake, Data: weapon.AttackShake));

            Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, weapon.AttackReloadTime);
        }

        FinishWeaponUse(weapon);
    }

    private void TickStaff()
    {
        if (Rpg.Inventories[0].Equipped is not RpgWeapon weapon
            || weapon.ClassName.ToLowerInvariant() is not ("stafffire" or "staffsummon"))
        {
            return;
        }

        // GC:100BFD00: the staff's rest starts anew every tick it is in an action (state ≠ 255); a
        // raised shield is one (100BFB20: states 0/1), so its own regeneration waits while the
        // shield drains — before, after MANAREG_DELAY it outran the drain and the shield held for ever.
        if (StaffShield >= 0) { _staffIdleTicks = 0; }
        _staffIdleTicks++;
        if (StaffShield >= 0 && World.Tick >= _staffManaTick)
        {
            if (!SpendMana(weapon.ShieldManaCost))
            {
                ReleaseSecondary();
            }
            else
            {
                _staffManaTick = World.Tick + Math.Max(1, weapon.ShieldManaDrawDelay);
            }
        }

        if (_staffIdleTicks > weapon.ManaRegenDelay && weapon.ManaRegenRate > 0
            && (_staffIdleTicks - weapon.ManaRegenDelay) % (weapon.ManaRegenRate + 1) == 0)
        {
            Rpg.RestoreMana(weapon.ManaRegenAmount);
        }

        SyncHealthFromRpg();
    }

    /// <summary>
    /// ReviewV9 G9-1: the character this one fights for — its summoner when it is a companion
    /// (created with the summoner as its owner and still among its companions), else itself. A
    /// companion took its summoner's team, which made it an ally; in the modes every player's team
    /// is −4, an enemy of all (decision 41), so the team alone made the golem turn on its summoner.
    /// </summary>
    internal CharacterObject Camp => World[Owner] is CharacterObject summoner && summoner.Summoned(Index) ? summoner : this;

    private bool Summoned(int index)
    {
        foreach (var companion in _companions)
        {
            if (World.Resolve(companion.Reference) == index) { return true; }
        }

        return false;
    }

    /// <summary>
    /// Makes a created character (its owner this one) a companion: the summoner's team, AI control, the
    /// list, its own term — the companion counts it down itself, so it ends whatever the teams and the
    /// summoner's fate (ReviewV10 H-1: the blow that ended it was dropped as an ally's).
    /// </summary>
    internal void Enlist(int companion, RpgWeapon weapon)
    {
        World.Send(companion, new ObjectMessage(GameMessages.SetTeam, Team, Sender: Index));
        World.Send(companion, new ObjectMessage(GameMessages.AiControl, 1, Sender: Index));
        World.Send(companion, new ObjectMessage(GameMessages.CompanionDuration, weapon.CompanionDuration, Sender: Index));
        _companions.Add((World.Reference(companion), weapon));
    }

    /// <summary>A player's new body leads the companions of the old one, which have it as their owner by now.</summary>
    internal void TakeCompanions(CharacterObject previous)
    {
        _companions.AddRange(previous._companions);
        previous._companions.Clear();
        PruneCompanions();
    }

    private void FireCompanion(RpgWeapon weapon)
    {
        if (string.IsNullOrEmpty(weapon.Summon))
        {
            return;
        }

        PruneCompanions();
        if (_companions.Count(companion => ReferenceEquals(companion.Weapon, weapon)) >= weapon.MaximumCompanions)
        {
            return;
        }

        var aim = AimMatrix();
        var forward = new Vector3(aim.M11, aim.M12, aim.M13);
        // GC:100C27F0: the margin before whatever stands ahead, no nearer than the least range, and down
        // from there to the ground. A refusal shows its effect at the obstacle.
        var distance = weapon.SummonMaximumRange - weapon.SummonMargin;
        var obstacle = CollisionInfo.Create();
        if (World.Physics.IntersectLine(aim.Translation, aim.Translation + (forward * distance), CollisionFlags.Projectile,
                CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject | CollisionFlags.Character,
                MediumFlags.Solid | MediumFlags.PhysSolid, Index, true, ref obstacle) && obstacle.IsHit)
        {
            distance = Vector3.Distance(aim.Translation, obstacle.Point) - weapon.SummonMargin;
            if (distance < weapon.SummonMinimumRange)
            {
                CreateEffect(weapon.SummonFail, EffectMatrix(obstacle.Point + (obstacle.Plane.Normal * 5), obstacle.Plane.Normal), Index);
                return;
            }
        }

        var wanted = aim.Translation + (forward * distance);
        var hit = CollisionInfo.Create();
        if (!World.Physics.IntersectLine(wanted, wanted - (Vector3.UnitZ * weapon.SummonMaximumRange * 2),
                CollisionFlags.None, CollisionFlags.World | CollisionFlags.PhysModel,
                MediumFlags.Solid | MediumFlags.PhysSolid, Index, true, ref hit) || !hit.IsHit)
        {
            CreateEffect(weapon.SummonFail, aim, Index);
            return;
        }

        if (!SpendMana(weapon.SummonManaCost))
        {
            return;
        }

        var matrix = EffectMatrix(hit.Point + (Vector3.UnitZ * 5), forward with { Z = 0 });
        var companion = World.Create(weapon.Summon, matrix, Index);
        if (companion < 0)
        {
            Rpg.RestoreMana(weapon.SummonManaCost);
            return;
        }

        Enlist(companion, weapon);
        World.Send(Index, new ObjectMessage(GameMessages.CameraShake, Data: weapon.SummonShake));
        _stunTicks = Math.Max(_stunTicks, weapon.SummonStallTime);
        Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, weapon.SummonReloadTime);
        FinishWeaponUse(weapon);
    }

    // GC:100C1900: a companion frees its place when its body is gone, not at its death.
    private void PruneCompanions()
    {
        for (var i = _companions.Count - 1; i >= 0; i--)
        {
            if (World.Resolve(_companions[i].Reference) < 0) { _companions.RemoveAt(i); }
        }
    }

    private bool PrepareAmmo(RpgWeapon weapon, out int reloadDelay)
    {
        reloadDelay = 0;
        if (!weapon.Flags.HasFlag(RpgItemFlags.NeedAmmo))
        {
            return true;
        }

        if (AmmoFor(weapon) is not { } ammo)
        {
            return !weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase) && weapon.NumItems > 0;
        }

        if (weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase))
        {
            return ammo.Loaded > 0;
        }

        var capacity = MagazineCapacity(weapon, ammo);
        if (capacity > 0 && ammo.Loaded == 0)
        {
            if (!ammo.Load(capacity))
            {
                return false;
            }

            reloadDelay = StartMagazineReload(weapon);
        }

        return capacity > 0 ? ammo.Loaded > 0 : ammo.NumItems > 0;
    }

    private bool ConsumeAmmo(RpgWeapon weapon)
    {
        if (!weapon.Flags.HasFlag(RpgItemFlags.NeedAmmo) || weapon.Flags.HasFlag(RpgItemFlags.NoConsume))
        {
            return true;
        }

        if (AmmoFor(weapon) is not { } ammo)
        {
            return weapon.ConsumeItem();
        }

        return MagazineCapacity(weapon, ammo) > 0 ? ammo.Fire() : ammo.Consume();
    }

    internal void AiEquipInitial() { Equip(); CharacterStep.UpdateItemStance(ref Core, State); }
    internal RpgAmmo? AiAmmo(RpgWeapon weapon) => weapon.IsBow || weapon.IsCrossbow ? PreferredAiAmmo(weapon) : AmmoFor(weapon);
    // The AI asks every tick (RefreshWeapons, Usable, Aim), so a plain loop instead of LINQ
    // (#242, #180): the first stack of the highest priority wins, as the stable sort did.
    private RpgAmmo? PreferredAiAmmo(RpgWeapon weapon)
    {
        var items = Rpg.Inventories[1].Items;
        RpgAmmo? best = null; var bestPriority = -1;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not RpgAmmo ammo || !weapon.LinkedItemTypes.Contains(ammo.ItemType)
                || ammo.NumItems <= 0 && ammo.Loaded <= 0)
            {
                continue;
            }

            // AI_TYPE is upper case from parsing (RpgItem), so this copies nothing.
            var priority = ammo.AiType.ToUpperInvariant() switch
            { "AMMO_SNIPER" => 4, "AMMO_BURST_EXPLOSIVE" => 3, "AMMO_BURST_FIRE" => 2, "AMMO_BURST" => 1, _ => 0 };
            if (priority > bestPriority) { best = ammo; bestPriority = priority; }
        }

        return best;
    }
    internal void AiSelectAmmo(RpgWeapon weapon)
    {
        if (weapon.IsBow || weapon.IsCrossbow)
        { if (PreferredAiAmmo(weapon) is { } ammo) { Rpg.Inventories[1].Select(ammo.ItemType, Rpg); } }
    }

    private RpgAmmo? AmmoFor(RpgWeapon weapon)
    {
        // A mask, not HasFlag: unoptimized (tier-0) code boxes both enum values, 48 B a call.
        if (weapon.LinkedItemTypes.Count == 0 || (weapon.Flags & RpgItemFlags.Consume) != 0)
        {
            return null;
        }

        var items = Rpg.Inventories[1];
        if (items.Equipped is RpgAmmo equipped
            && (weapon.LinkedItemTypes.Count == 0 || weapon.LinkedItemTypes.Contains(equipped.ItemType)))
        {
            return equipped;
        }

        var list = items.Items;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is RpgAmmo ammo && weapon.LinkedItemTypes.Contains(ammo.ItemType)) { return ammo; }
        }

        return null;
    }

    private static int MagazineCapacity(RpgWeapon weapon, RpgAmmo ammo) =>
        weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
        && ammo.ClassName.Equals("burstammo", StringComparison.OrdinalIgnoreCase) ? weapon.MaximumLoadedArrows
        : weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase) ? 1
        : weapon.MagazineSize > 0 ? weapon.MagazineSize : Math.Max(0, ammo.MagazineSize);

    private void FinishWeaponUse(RpgWeapon weapon)
    {
        World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(weapon.SoundCast));
        Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, weapon.ReloadTime);
    }

    private void PlayItemAnimation(string? animation)
    {
        if (!string.IsNullOrEmpty(animation))
        {
            SetFullBody(AnimationReferences.Parse(World.Resources, animation));
        }
    }

    private string? BowAnimation(RpgWeapon bow, string action) =>
        bow.BowAnimation(action, (Core.Flags & CharacterFlags.Crouching) != 0);

    private int BowAnimationTicks(RpgWeapon bow, string action)
    {
        var animation = AnimationReferences.Parse(World.Resources, BowAnimation(bow, action));
        if (Animations.Find(animation) is not { } sequence) { return 0; }
        // Ответ 0x1024: целые такты длительности с ANIMTIMESCALE, как CharacterAnimation.
        return Math.Max(1, (int)(sequence.Duration * TickTime.PerSecond / Math.Max(.01f, State.AnimationTimeScale)));
    }

    private void PlayBowAnimation(RpgWeapon bow, string action, bool finite = false)
    {
        PlayItemAnimation(BowAnimation(bow, action));
        _bowAnimation = Core.Anim2;
        _bowAnimationEnd = finite ? World.Tick + BowAnimationTicks(bow, action) : -1;
    }

    private Matrix4x4 AimMatrix()
    {
        if (IsAiControlled && Brain.Weapon?.AimMatrix is { } aiAim) { return aiAim; }
        var matrix = EngineAngles.Matrix(_motion.Look);
        matrix.Translation = World.WorldMatrix(Index).Translation
            + ((Core.Flags & CharacterFlags.Crouching) != 0 ? State.CameraCrouchHead : State.CameraStandHead);
        return matrix;
    }

    internal Matrix4x4 ProjectileAimMatrix(DamageType damageType)
    {
        var matrix = AimMatrix();
        if ((State.AimFlags & 4) == 0 || World[World.Resolve(_aimTarget)] is not CharacterObject target)
        {
            return matrix;
        }

        // 1014F7C0 → 1014D5E0: центр узла груди 8 в текущей позе, не центр hit solid.
        Vector3 point;
        if (target.Pose() is { Skeleton.Nodes.Count: > 8 } pose)
        {
            point = Vector3.Transform(pose.Skeleton.Nodes[8].Center, pose.Pose.Matrices[8]);
        }
        else
        {
            point = World.Physics.Bounds(target.Index).Center + new Vector3(0, 0, 5.25f);
        }

        var hit = CollisionInfo.Create() with { TraceMode = 2 };
        if (!World.Physics.IntersectLine(matrix.Translation, point, CollisionFlags.None,
                (CollisionFlags)0x27, (MediumFlags)3, Index, true, ref hit)
            || hit.Object != target.Index
            || _aimHitCode is { } manual && target.DamageFactor(manual, damageType) >= target.DamageFactor(hit.HitCode, damageType))
        {
            return matrix;
        }

        var direction = EngineAngles.Normalize(point - matrix.Translation);
        matrix.M11 = direction.X;
        matrix.M12 = direction.Y;
        matrix.M13 = direction.Z;
        var aimed = EngineAngles.Matrix(EngineAngles.FromMatrix(matrix));
        aimed.Translation = matrix.Translation;
        return aimed;
    }

    internal Vector3? MuzzlePosition(RpgItem item, float timeOffset = 0)
    {
        if (HeldItemMatrix(item, timeOffset) is not { } held || item.Model is not { Length: > 0 }
            || World.Files.GetXmd(ResourceNames.Model(item.Model))?.Skeleton is not { } skeleton
            || (uint)item.MuzzleAttachPoint >= (uint)skeleton.AttachPoints.Count)
        {
            return null;
        }

        return Vector3.Transform(skeleton.AttachPoints[item.MuzzleAttachPoint], held);
    }

    // GC:10094540: рот Dragon — точка 5 тела на узле 12, с направлением матрицы объекта.
    internal Matrix4x4 AiDragonWeaponMatrix()
    {
        var matrix = World.WorldMatrix(Index);
        if (Pose() is { } pose && pose.Pose.Matrices.Length > 12)
        {
            var node = pose.Pose.Matrices[12];
            matrix.Translation = pose.Skeleton.AttachPoints.Count > 5
                ? Vector3.Transform(pose.Skeleton.AttachPoints[5], node) : node.Translation;
        }
        return matrix;
    }

    // GC:10092DA0: направление тела, точка2 скелета на узле10; это не MUZZLEATTACHPOINT предмета.
    internal Matrix4x4 AiVatarStompMatrix()
    {
        var matrix = World.WorldMatrix(Index);
        if (Pose() is { } pose && pose.Pose.Matrices.Length > 10)
        {
            var node = pose.Pose.Matrices[10];
            matrix.Translation = pose.Skeleton.AttachPoints.Count > 2
                ? Vector3.Transform(pose.Skeleton.AttachPoints[2], node) : node.Translation;
        }
        return matrix;
    }

    // GC:10077240: мировые точки костей 11/15, без выдуманной зоны попадания при отсутствии модели.
    internal (Vector3 Head, Vector3 Hand) AiZuranaPoints()
    {
        var invalid = new Vector3(float.MaxValue);
        if (Pose() is not { } pose) { return (invalid, invalid); }
        var matrices = pose.Pose.Matrices;
        return (matrices.Length > 11 ? Vector3.Transform(new Vector3(40, 0, 380), matrices[11]) : invalid,
            matrices.Length > 15 ? Vector3.Transform(new Vector3(0, -120, 170), matrices[15]) : invalid);
    }

    private float RandomSigned() => ((float)World.RandomFraction() * 2) - 1;

    private bool SpendMana(int amount)
    {
        var spent = Rpg.SpendMana(amount);
        if (!spent) { State.HudFlash = World.Tick; }
        return spent;
    }

    private int CreateEffect(string? template, in Matrix4x4 matrix, int owner) =>
        string.IsNullOrEmpty(template) ? -1 : World.Create(template, matrix, owner);

    private static Matrix4x4 EffectMatrix(Vector3 point, Vector3 normal)
    {
        var x = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitX;
        var helper = MathF.Abs(Vector3.Dot(x, Vector3.UnitZ)) < 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        var y = Vector3.Normalize(Vector3.Cross(helper, x));
        var z = Vector3.Cross(x, y);
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0,
            point.X, point.Y, point.Z, 1);
    }
}
