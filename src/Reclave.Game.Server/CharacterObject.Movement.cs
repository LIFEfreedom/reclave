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
    private CharacterMotion _motion = CharacterMotion.Default;
    private CharacterKeyFlags _keyFlags;
    /// <summary>GC character+876; кооператив использует общие такты сервера.</summary>
    public int CutsceneSkipTick { get; private set; } = -1;
    private int _cutsceneStartTick = -1;
    private ObjectReference _pendingCutsceneCamera = ObjectReference.None;
    public int CutsceneStartTick => _cutsceneStartTick;
    /// <summary>An in-game scene shows itself to this character, or is about to once the screen is dark.</summary>
    internal bool InCutscene => (Core.Flags & CharacterFlags.CutsceneCamera) != 0 || _cutsceneStartTick >= 0;
    private readonly CharacterAnimator _animator = new();
    private CharacterAnimationSource? _animations;
    private CharacterPose? _pose;
    private int _poseModel;
    private int _poseTick = int.MinValue;
    private bool _hideWhenDead;
    private ObjectReference _mount = ObjectReference.None;

    // A player with no place near its start waits for one (fork 6 of stage 4): where it was put, and the
    // box it appears with.
    private bool _waitingForPlace;
    private Vector3 _placeOrigin;
    private CharacterPhysicsType _placeType;
    // Замена живого NPC новым телом игрока не является смертью цели.
    internal void RetireForPossession()
    { World.Destroy(Index); }

    /// <summary>Waits for 0x100B to appear.</summary>
    public bool IsWaitingToSpawn => (_keyFlags & CharacterKeyFlags.WaitSpawn) != 0;

    /// <summary>A player that found no place near its start waits for one, invisible and without a box.</summary>
    public bool IsWaitingForPlace => _waitingForPlace;

    /// <summary>ANIMLIST: its list of animations.</summary>
    public string AnimationList { get; private set; } = "";

    /// <summary>What the step keeps and no client gets (tests and the host's console read it).</summary>
    public CharacterMotion Motion => _motion;

    /// <summary>The animation of its ticks: the channels, the body's heading (clients get it in Anim1).</summary>
    public CharacterAnimator Animator => _animator;

    /// <summary>Its sequences: ANIMLIST and the world's references.</summary>
    public IAnimationSource Animations => _animations ??= new CharacterAnimationSource(World.Files, World.Resources, AnimationList);

    /// <summary>How far below a player's feet something must hold it up at a place near its start.</summary>
    public const float MaxDrop = 64;

    // What a player's way to a place near its start, and the floor under it, are: the world and the
    // models, solid to players.
    private const CollisionFlags PlaceWalls = CollisionFlags.World | CollisionFlags.PhysModel;
    private const MediumFlags PlaceSolid = MediumFlags.Solid | MediumFlags.PhysSolid | MediumFlags.PlayerSolid;
    protected override Vector3 OnPhysicsAcceleration(float step) => IsAiControlled && Brain.ScriptVelocityControlsAcceleration
        ? Vector3.Zero : CharacterStep.Acceleration(Side, Index, ref State, ref _motion);

    protected override int OnPhysicsEvent(PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info)
    {
        switch (code)
        {
            case PhysicsEvent.Collided:
                return CharacterStep.Collided(Side, Index, ref State, info);
            case PhysicsEvent.Hit:
                // Hit by something moving: a sleeping NPC wakes.
                _motion.Sleep = 0;
                return 0;
            default:
                return base.OnPhysicsEvent(code, other, time, step, value, info);
        }
    }

    protected override bool OnIntersectLine(Vector3 from, Vector3 to, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        if (!wantInfo || info.TraceMode == 0)
        {
            return base.OnIntersectLine(from, to, mask, wantInfo, ref info);
        }

        var pose = Pose();
        if (pose is null)
        {
            return false;
        }

        if (World.DiagnosticMeleeTrace is { } solidTrace && (_traceSolidTick != World.Tick || _traceSolidIndex != Index))
        {
            _traceSolidTick = World.Tick;
            _traceSolidIndex = Index;
            solidTrace(FormattableString.Invariant($"tick {World.Tick} victim traced index {Index} model {Core.Model0}"));
            if (World.Files.GetXmd(World.Resources.NameOf(Core.Model0)) is { } tracedBody)
            {
                foreach (var solid in tracedBody.Solids)
                {
                    if ((uint)solid.Node >= (uint)pose.Pose.Matrices.Length || LocalBounds(solid) is not { } bounds)
                    {
                        continue;
                    }

                    var matrix = pose.Pose.Matrices[solid.Node];
                    var min = new Vector3(float.PositiveInfinity);
                    var max = new Vector3(float.NegativeInfinity);
                    for (var corner = 0; corner < 8; corner++)
                    {
                        var local = new Vector3((corner & 1) == 0 ? bounds.Min.X : bounds.Max.X,
                            (corner & 2) == 0 ? bounds.Min.Y : bounds.Max.Y, (corner & 4) == 0 ? bounds.Min.Z : bounds.Max.Z);
                        var world = Vector3.Transform(local, matrix);
                        min = Vector3.Min(min, world);
                        max = Vector3.Max(max, world);
                    }

                    var at = World.WorldMatrix(Index).Translation;
                    solidTrace(FormattableString.Invariant(
                        $"tick {World.Tick} victim solid node {solid.Node} code {solid.HitCode} world ({Relative(min, at)})..({Relative(max, at)})"));
                }
            }
        }

        var bladeRadius = info.TraceMode == MeleeThickTraceMode ? MeleeBladeRadius : 0f;
        var result = info;
        var hit = false;
        hit |= IntersectItem(State.WeaponModel, State.WeaponNode, State.WeaponPoint, State.WeaponTurnsY, State.WeaponTurnsZ);
        hit |= IntersectItem(State.ShieldModel, State.ShieldNode, State.ShieldPoint, State.ShieldTurnsY, State.ShieldTurnsZ);
        if (World.Files.GetXmd(World.Resources.NameOf(Core.Model0)) is { } body)
        {
            // Indexed, not foreach: the solids are an IReadOnlyList, whose boxed enumerator cost
            // 32 B on every AI line-of-sight trace that reached a character (#242, #180).
            var solids = body.Solids;
            for (var i = 0; i < solids.Count; i++)
            {
                var solid = solids[i];
                if ((uint)solid.Node < (uint)pose.Pose.Matrices.Length)
                {
                    hit |= IntersectSolid(solid, pose.Pose.Matrices[solid.Node], solid.Node);
                }
            }
        }

        info = result;
        return hit;

        bool IntersectItem(int resource, int node, int point, float turnsY, float turnsZ)
        {
            if (resource == 0 || World.Files.GetXmd(World.Resources.NameOf(resource)) is not { } model)
            {
                return false;
            }

            var grip = model.Skeleton is { AttachPoints.Count: > 0 } skeleton ? skeleton.AttachPoints[0] : Vector3.Zero;
            if (pose.ItemMatrix(node, point, grip, turnsY, turnsZ) is not { } matrix)
            {
                return false;
            }

            var found = false;
            var solids = model.Solids;
            for (var i = 0; i < solids.Count; i++)
            {
                found |= IntersectSolid(solids[i], matrix, node);
            }

            return found;
        }

        bool IntersectSolid(XmdSolid solid, in Matrix4x4 matrix, int node)
        {
            if (!Matrix4x4.Invert(matrix, out var inverse)
                || !CollisionMath.SegmentSolid(solid, Vector3.Transform(from, inverse), Vector3.Transform(to, inverse),
                    bladeRadius, out var contact)
                || result.IsHit && contact.Fraction >= result.Time)
            {
                return false;
            }

            result.IsHit = true;
            result.Time = contact.Fraction;
            result.Point = Vector3.Lerp(from, to, contact.Fraction);
            result.LocalPoint = contact.Point;
            result.Plane = Plane.Transform(contact.Plane, matrix);
            result.Node = node;
            result.HitCode = contact.HitCode;
            result.NodeInverse = inverse;
            return true;
        }
    }

    private CharacterPose? Pose(float timeOffset = 0)
    {
        if (_poseModel != Core.Model0)
        {
            var oldPose = _pose;
            _poseModel = Core.Model0;
            _pose = Core.Model0 == 0 || World.Files.GetXmd(World.Resources.NameOf(Core.Model0))?.Skeleton is not { } skeleton
                ? null
                : new CharacterPose(skeleton, (uint)Index | ((uint)Generation << 16));
            if (oldPose is not null && _pose is not null) { _pose.CopyBlinkFrom(oldPose); }
            _poseTick = int.MinValue;
        }

        if (_pose is not null && (_poseTick != World.Tick || timeOffset != 0))
        {
            // Сервер проверяет удар по позе на конец тика (100C4F40), без клиентской интерполяции.
            _pose.Evaluate(Animations, _animator, Core, State, World.WorldMatrix(Index), 1, timeOffset);
            _poseTick = timeOffset == 0 ? World.Tick : int.MinValue;
        }

        return _pose;
    }

    // A full-body animation (10137B70): its number in Anim2 from this tick, when there is such a
    // sequence; 0 ends it.
    private void SetFullBody(int animation)
    {
        if (animation < 0 || (animation != 0 && Animations.Find(animation) is null))
        {
            return;
        }

        Core.Anim2 = unchecked((short)animation);
        Core.AnimationTick = State.Clock;
    }

    // FORCEANIM plays on and on (10139C00): whenever it is not the full-body animation it starts
    // again, FORCEANIMSTARTTIME into it, and the character is in the dying-or-forced state.
    private void ForceAnimation()
    {
        if (_forced == -1 || (ushort)Core.Anim2 == _forced)
        {
            return;
        }

        SetFullBody(_forced);
        Core.AnimationTick = State.Clock - _forcedStart;
        CharacterStep.SetAnimationState(ref Core, 6);
    }

    private void Control(ICharacterSide side)
    {
        ControlFrame? frame = null;
        var stands = false;
        if (!IsAiControlled && State.PlayerNumber >= 0 && World.PlayerOfObject(Index) is { Client: >= 0 } player)
        {
            frame = player.Frame;
            stands = !player.Moves;
        }
        else if (!IsDead && World.Resolve(_mount) < 0)
        {
            frame = Brain.Devices.BuildFrame(AiWorld.Of(World).MoveEnabled);
            if (Brain.Devices.ConsumeSound() is { } sound)
            { World.Send(Index, new ObjectMessage(GameMessages.CharacterSound, sound)); }
            if (Brain.Devices.AnimationStarted && Brain.Devices.Animation is { } animation)
            { World.Send(Index, new ObjectMessage(GameMessages.CharacterAnimation, animation, 1)); }
        }

        if (IsAiControlled && !IsDead) { Brain.PrepareScriptMotion(); }
        if (IsAiControlled && frame is not null && AiControlFrame is { } controlFrame) { frame = controlFrame(frame); }
        CharacterStep.Refresh(side, Index, ref State, ref _motion, frame, stands);
        if (IsAiControlled && !IsDead) { Brain.ApplyScriptMotion(); }
        SettleHeldBlows();
    }

    internal bool ProcessControl(in ControlRecord record)
    {
        // The block the records before this one raised takes the blows held for it.
        SettleHeldBlows();
        if (record.Type == ControlType.Command && record.Size > 0 && record[0] == ControlCommands.ShownTick)
        {
            TakeShownTick(record);
            return true;
        }

        if (record.Type == ControlType.Command && record.Size > 0 && record[0] == ControlCommands.SkipInGameCutscene)
        {
            if (World[ServerWorld.GameObjectIndex] is GameObject game) { game.RequestCutsceneSkip(this); }
            return true;
        }
        if (record.Type == ControlType.Command && record.Size > 0 && record[0] == ControlCommands.GiveAll)
        {
            // GC10134AD0, команда34: переключает бессмертие, не выдаёт предметы.
            if (World.PlayerOfObject(Index) is { Cheats: true })
            { State.Options ^= CharacterOptions.GiveAll; World.Log?.Invoke($"giveall: объект={Index}; включён={(State.Options & CharacterOptions.GiveAll) != 0}; запись={record.Number}."); }
            return true;
        }
        if ((Core.Flags & CharacterFlags.CutsceneCamera) != 0) { return true; }
        if (World.Resolve(_mount) is var mount and >= 0)
        {
            if (World.Send(mount, new ObjectMessage(GameMessages.SiegeControl, Sender: Index, Data: record)) != 0)
            {
                return true;
            }

            ClearMount();
        }

        if (record.Type == ControlType.ActivateItem)
        {
            // GC:10134AD0 case 7 refuses it only on a ladder. A dead hero refuses it too - a potion
            // pressed right after the killing blow played its drink on the body before the defeat screen.
            if (IsDead || CharacterStep.ControlModeOf(Core) == ControlMode.Ladder) { return true; }
            var identifier = Encoding.UTF8.GetString(record.DataArray()).Trim();
            var item = identifier.Length > 0 && (char.IsAsciiDigit(identifier[0]) || identifier[0] is '-' or '+')
                ? Rpg.Inventories.SelectMany(inventory => inventory.Items).FirstOrDefault(candidate => candidate.ItemType == KeyFlags.Number(identifier))
                : Rpg.Inventories.SelectMany(inventory => inventory.Items).FirstOrDefault(candidate => candidate.Name.Equals(identifier, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                // GC:1014B010/100CCE30: зелье применяется временно, выбор второй руки сохраняется.
                if (item is RpgPotion potion)
                {
                    var equipped = ReferenceEquals(Rpg.Inventories[potion.ItemType >> 8].Equipped, potion);
                    if (potion.Activate(Rpg, EasyHealing)) { BeginPotionUse(potion, equipped); }
                    return true;
                }

                var inventory = item.ItemType >> 8;
                if (!ReferenceEquals(Rpg.Inventories[inventory].Equipped, item) && Rpg.Select(inventory, item.ItemType, forced: true))
                {
                    BeginEquip(inventory);
                }

                item.Activate(Rpg);
                SyncHealthFromRpg();
            }

            return true;
        }

        if (record.Type != ControlType.Command || record.Size == 0 || record[0] is < ControlCommands.NextWeapon or > ControlCommands.PreviousItem)
        {
            return false;
        }

        // A dead hero changes no weapon or item either: the equip animation played on the body.
        if (IsDead || (State.HeadMedium & MediumFlags.Liquid) != 0 || CharacterStep.ControlModeOf(Core) == ControlMode.Ladder)
        {
            return true;
        }

        var changed = record[0] switch
        {
            ControlCommands.NextWeapon => Rpg.SelectRelative(0, 1),
            ControlCommands.PreviousWeapon => Rpg.SelectRelative(0, -1),
            ControlCommands.Weapon when record.Size > 1 => Rpg.Select(0, record[1]),
            ControlCommands.NextItem => Rpg.SelectRelative(1, 1),
            ControlCommands.PreviousItem => Rpg.SelectRelative(1, -1),
            _ => false,
        };
        if (changed)
        {
            BeginEquip(record[0] is ControlCommands.NextItem or ControlCommands.PreviousItem ? 1 : 0);
        }

        return true;
    }

    internal void ScheduleCutsceneSkip() => CutsceneSkipTick = World.Tick + 8;

    private bool StartInGameCutscene(int camera)
    {
        Dismount();
        if (World[ServerWorld.GameObjectIndex] is not GameObject game
            || camera > 0 && (camera == Index || World[camera] is not { IsDestroyed: false })) { return false; }
        var target = camera > 0 ? World.Reference(camera) : new ObjectReference(camera, 0);
        if (_cutsceneStartTick >= 0 && World.Tick < _cutsceneStartTick)
        { _pendingCutsceneCamera = target; }
        else if ((Core.Flags & CharacterFlags.CutsceneCamera) != 0)
        {
            World.Send(Index, new ObjectMessage(GameMessages.CutsceneCamera, camera));
            game.SetInGameCutsceneWindow(this, true);
        }
        else if ((game.State.Color(World.Tick) >> 24) >= 200 || camera <= 0)
        { ActivateCutscene(target); }
        else
        {
            if (World.Tick > int.MaxValue - 8) { return false; }
            World.Send(game.Index, new ObjectMessage(GameMessages.Fade, 300));
            _cutsceneStartTick = World.Tick + 8; _pendingCutsceneCamera = target;
        }
        if (!IsSpectator) { SetFlag(CharacterFlags.Immobile | CharacterFlags.Hidden, true); }
        AiWorld.Of(World).ScriptOnly = true;
        World.Log?.Invoke($"Начало сцены: персонаж={Index}, камера={camera}, запрос={World.Tick}, назначение={_cutsceneStartTick}.");
        return true;
    }

    internal void RefreshCutsceneStart()
    {
        if (_cutsceneStartTick < 0 || World.Tick < _cutsceneStartTick) { return; }
        var target = _pendingCutsceneCamera;
        _cutsceneStartTick = -1; _pendingCutsceneCamera = ObjectReference.None;
        if (target.Index > 0 && World.Resolve(target) < 0)
        {
            // Р15: удалённая камера не оставляет игрока скрытым и не берёт новый объект её слота.
            if (World[ServerWorld.GameObjectIndex] is GameObject game) { game.EndInGameCutscene(this); }
            SetFlag(CharacterFlags.Immobile | CharacterFlags.Hidden, false);
            World.Log?.Invoke($"Отменён старт сцены: камера {target.Index}/{target.Generation} удалена.");
            return;
        }
        ActivateCutscene(target);
    }

    private void ActivateCutscene(ObjectReference target)
    {
        World.Send(Index, new ObjectMessage(GameMessages.CutsceneCamera, target.Index));
        if (World[ServerWorld.GameObjectIndex] is not GameObject game) { return; }
        game.SetInGameCutsceneWindow(this, true);
        World.Send(game.Index, new ObjectMessage(GameMessages.Fade, -500));
        World.Log?.Invoke($"Камера сцены: назначена={target.Index}/{target.Generation}, персонаж={Index}, такт={World.Tick}.");
    }

    internal void RefreshCutsceneOrbit()
    {
        if ((Core.Flags & CharacterFlags.CutsceneCamera) == 0 || State.CutsceneTarget != 0) { return; }
        SetFlag(CharacterFlags.Immobile | CharacterFlags.Hidden, true);
        State.CutsceneAngle += 0.005f;
        // GC:10133EE0: строгое сравнение; округление каждого сложения влияет на последний такт.
        if (CutsceneSkipTick < 0 && State.CutsceneMode != 0 && State.CutsceneAngle > State.CutsceneMode
            && World[ServerWorld.GameObjectIndex] is GameObject game && game.RequestCutsceneSkip(this))
        { State.CutsceneAngle = 0; }
    }

    // Игрок во время сцены может не присылать кадров управления; задержка всё равно истекает.
    internal void RefreshCutsceneSkip()
    {
        if (CutsceneSkipTick < 0 || World.Tick < CutsceneSkipTick) { return; }
        CutsceneSkipTick = -1;
        if (World[ServerWorld.GameObjectIndex] is GameObject game && game.BeginCutsceneTimeLeap(this))
        { _keyFlags |= CharacterKeyFlags.TimeLeap; }
    }

    internal void ResetCutsceneSkip(bool restoreFade = false)
    {
        CutsceneSkipTick = -1;
        _keyFlags &= ~CharacterKeyFlags.TimeLeap;
        if (World[ServerWorld.GameObjectIndex] is GameObject game) { game.CancelCutsceneSkip(this, restoreFade); }
    }

    private void UpdateAimTarget()
    {
        State.FocusTarget = 0; State.FocusGeneration = 0;
        State.AimFlags = 0;
        State.AimHitCode = 0;
        _aimHitCode = null;
        if (PlayerNumber < 0 || (State.Options & CharacterOptions.RawInput) != 0
            || (Core.Flags & (CharacterFlags.Dead | CharacterFlags.Noclip)) != 0)
        {
            _aimTarget = ObjectReference.None;
            State.AimTarget = -1;
            State.AimLock = 0;
            State.AimPrecision = 255;
            State.AimRadius = 0;
            State.AimRange = 500;
            return;
        }

        var aim = AimMatrix();
        var direction = new Vector3(aim.M11, aim.M12, aim.M13);
        var center = World.Physics.Bounds(Index).Center + new Vector3(0, 0, 5);
        var previous = World.Resolve(_aimTarget);
        var weapon = Rpg.Inventories[0].Equipped as RpgWeapon;
        if (weapon is not null && (weapon.Flags & (RpgItemFlags.Aiming | RpgItemFlags.AutoAim)) != 0)
        { State.AimFlags = 1; }
        var speedFactor = Math.Clamp(Core.Velocity.Length() * 0.25f, 1, 10);
        CharacterObject? target = null;
        var distance = float.MaxValue;
        var radius = 0f;
        var bestScore = float.MaxValue;
        var strong = false;
        var cone = 0.5f;

        // 1014DB70: точный захват важнее близкого промаха; внутри них — дистанция и оценка.
        foreach (var obj in World.Objects)
        {
            if (obj is not CharacterObject candidate || candidate == this || candidate.IsDead
                || candidate.IsWaitingToSpawn || candidate.IsWaitingForPlace || !candidate.IsAwake
                // Ремейк (decisions.md 56): союзник не захватывается, иначе автоприцел и самонаведение
                // посоха уводят снаряд к ближнему союзнику вместо врага за ним.
                || IsAlly(candidate))
            {
                continue;
            }

            var bounds = World.Physics.Bounds(candidate.Index);
            var point = bounds.Center + new Vector3(0, 0, 5);
            var along = Vector3.Dot(direction, point - center);
            var range = Math.Min(candidate._maxTargetingDistance, weapon?.Range ?? float.MaxValue);
            if (along < 1 || along > range + (previous >= 0 ? 5 : -5))
            {
                continue;
            }

            var offset = point - aim.Translation;
            var miss = (offset - (direction * Vector3.Dot(direction, offset))).Length() * 0.52631581f;
            var candidateRadius = (bounds.Max - bounds.Min).Length() * 0.25f / speedFactor;
            if (((int)candidate._keyFlags & 0x200) != 0)
            {
                candidateRadius = 0;
            }

            // В 1014DF8F множитель сохраняется между кандидатами, а не сбрасывается в цикле.
            if (along < 100)
            {
                cone *= ((1 - (along * 0.01f)) * 3) + 1;
            }

            var ratio = miss / along;
            var candidateStrong = miss < candidateRadius && ratio < cone;
            var score = (along * 0.1f) + ratio;
            if (candidateStrong ? strong && along >= distance
                    : strong || miss > 100 || ratio > cone || score >= bestScore)
            {
                continue;
            }

            var sight = CollisionInfo.Create();
            if (!World.Physics.IntersectLine(aim.Translation, point, CollisionFlags.None,
                    (CollisionFlags)0x27, (MediumFlags)3, Index, true, ref sight)
                || !sight.IsHit || sight.Object != candidate.Index)
            {
                continue;
            }

            target = candidate;
            distance = along;
            radius = candidateRadius;
            bestScore = candidateStrong ? 0 : score;
            strong = candidateStrong;
        }

        var index = target?.Index ?? -1;
        var autoAim = target != null && weapon != null && (weapon.Flags & RpgItemFlags.AutoAim) != 0;
        State.AimLock = autoAim && previous == index ? Math.Min(2, State.AimLock + TickTime.Seconds) : 0;
        _aimTarget = index >= 0 ? World.Reference(index) : ObjectReference.None;
        State.AimTarget = (short)index;
        State.AimRadius = radius;
        State.AimRange = target != null || weapon != null
            ? unchecked((ushort)(unchecked((ushort)(int)(target != null ? distance : weapon!.Range)) * 1.5f))
            : (ushort)500;

        // Прямой луч не заменяет выбор в конусе: он лишь сохраняет ручную часть тела для 1014F7C0.
        var hit = CollisionInfo.Create() with { TraceMode = 2 };
        if (World.Physics.IntersectLine(aim.Translation, aim.Translation + (direction * (State.AimRange + 200)),
                CollisionFlags.None, (CollisionFlags)0x27, (MediumFlags)3, Index, true, ref hit)
            && hit.IsHit && World[hit.Object] is CharacterObject manual
            && hit.Time * (State.AimRange + 200) < manual._maxTargetingDistance)
        {
            State.AimHitCode = unchecked((byte)(hit.HitCode | 0x80));
            State.FocusTarget = (ushort)manual.Index; State.FocusGeneration = manual.Generation;
            if (hit.Object == index)
            {
                _aimHitCode = hit.HitCode;
            }
        }

        State.AimPrecision = 255;
        if (target == null)
        {
            return;
        }

        // 1014E650 повторно проверяет более узкий конус; флаги помощи зависят от сложности.
        var targetBounds = World.Physics.Bounds(index);
        var targetPoint = targetBounds.Center + new Vector3(0, 0, 5);
        var accuracyRadius = (targetBounds.Max - targetBounds.Min).Length() * 0.25f / speedFactor;
        var targetOffset = targetPoint - aim.Translation;
        var targetMiss = (targetOffset - (direction * Vector3.Dot(direction, targetOffset))).Length() * 0.52631581f;
        var accuracyCone = distance < 100 ? ((1 - (distance * 0.01f)) * 1.5f) + 0.5f : 0.5f;
        var accurate = targetMiss < accuracyRadius && targetMiss / distance < accuracyCone && autoAim;
        if (!accurate && (targetMiss >= 100 || targetMiss / distance >= accuracyCone))
        {
            _aimTarget = ObjectReference.None;
            State.AimTarget = -1;
            State.AimLock = 0;
            State.AimRadius = 0;
            _aimHitCode = null;
            return;
        }

        var enabled = World[ServerWorld.GameObjectIndex] is GameObject { AutoAimEnabled: true };
        if (accurate)
        {
            State.AimRadius = accuracyRadius;
            State.AimPrecision = (byte)(State.AimLock * 127.5f);
            if (enabled) { State.AimFlags |= 4; }
        }
        else if (enabled && radius != 0)
        {
            State.AimFlags |= 2;
        }
    }

    internal void AiDeathAnimation(string name)
    { _deathAnimations = Enumerable.Repeat(AnimationReferences.Parse(World.Resources, name), 5).ToArray(); }
    internal void AiStopAnimation()
    { Core.Anim2 = 0; State.ReplacementAnimation = 0; }

    // Сценарная анимация ИИ останавливается в своём канале (GC:1009F0E0/1009F170 по флагу
    // полнотелой): полнотелая — 10137B70 с 0 (Anim2 и его такт), замещающая — 10137BE0 с 0 (только
    // замещающая и её такт). FORCEANIM трупа замещающая не трогает: иначе импульсы 5 и 0 на имя
    // `DoorBackholder` в Ark_Moor_D поднимали тела на ноги.
    internal void AiStopScriptAnimation(bool fullBody)
    {
        if (fullBody) { SetFullBody(0); }
        else { CharacterStep.Replace(State.Clock, ref State, 0); }
    }
    private void Spawn(CharacterPhysicsType type)
    {
        if ((_keyFlags & CharacterKeyFlags.SpawnDead) != 0)
        {
            Core.Flags |= CharacterFlags.Dead;
            Core.Flags &= ~CharacterFlags.WaitSpawn;
            type = CharacterPhysicsType.Dead;

            // A body from the start takes its FORCEANIM at once: a dead NPC's refresh never animates.
            ForceAnimation();
        }
        else
        {
            Core.Flags &= ~(CharacterFlags.Dead | CharacterFlags.WaitSpawn);
        }

        _keyFlags &= ~CharacterKeyFlags.WaitSpawn;
        if ((_keyFlags & CharacterKeyFlags.NoCrouch) != 0)
        {
            State.Options |= CharacterOptions.NoCrouch;
            Core.Flags |= CharacterFlags.NoCrouch;
        }

        if ((_keyFlags & CharacterKeyFlags.AlwaysVisible) != 0)
        {
            Core.Flags |= ObjectFlags.LinkInfinite;
        }

        if ((_keyFlags & CharacterKeyFlags.NoBlink) != 0)
        {
            State.Options |= CharacterOptions.NoBlink;
        }

        var side = Side;
        if (State.PlayerNumber < 0)
        {
            if (!PlaceNpc(side, type))
            {
                var at = Matrix4x4.CreateTranslation(World.WorldMatrix(Index).Translation);
                var stand = World.Create("Model", at);
                if (World[stand] is { } model)
                {
                    model.Core.Model0 = Core.Model0;
                }

                World.Log?.Invoke($"Computer controlled character could not be placed ({Name}, {ClassName}, {Dialogue})");
                Core.Sound0 = 0;
                Core.Sound1 = 0;
                World.Destroy(Index);
                return;
            }
        }
        else
        {
            _placeOrigin = World.WorldMatrix(Index).Translation;
            if (!PlacePlayer(side, type))
            {
                // Its own state, not noclip (the stage 4 network plan, fork 6): invisible, without
                // a box, its records doing nothing, until a place frees.
                World.Log?.Invoke($"No place for player {State.PlayerNumber} near {_placeOrigin}: it waits for one.");
                _waitingForPlace = true;
                _placeType = type;
                Core.Flags |= CharacterFlags.WaitSpawn;
                CharacterStep.SetPhysics(side, Index, ref State, ref _motion, CharacterPhysicsType.Noclip);
                World.Physics.PlaceAt(Index, _placeOrigin);
                return;
            }
        }

        Appear();
    }

    /// <summary>
    /// The rest of appearing (101462A0) once the character stands: it sends its velocity to all, takes
    /// its weapon and shield, its body faces the way it was placed. SPAWN_ANIM plays on the whole body
    /// and makes the character immobile for SPAWN_DURATION or the animation's length, with
    /// SPAWN_SOUND; the effects and a trigger_mount come with their stages.
    /// </summary>
    private void Appear()
    {
        State.PlacementRevision++;
        State.ServerImpactTick = -1;
        Core.Flags |= ObjectFlags.SendVelocity | CharacterFlags.BoundsByMatrix;
        Equip();
        var matrix = World.WorldMatrix(Index);
        CreateEffect(_spawnEffectGround, matrix, Index);
        matrix.Translation += new Vector3(0, 0, State.Height);
        CreateEffect(_spawnEffectCenter, matrix, Index);
        // It looks and turns its body the way it was placed (cd+488, cd+1600).
        var yaw = EngineAngles.FromMatrix(World.WorldMatrix(Index)).Z;
        _motion.Look.Z = yaw;
        Brain.Spawn();
        _animator.BodyYaw = CharacterAnimator.WrapHalf(yaw);
        Core.Anim1 = CharacterAnimator.WordOf(_animator.BodyYaw);
        State.LifeTick = 0;
        if (_spawnAnimation >= 0 && !IsDead)
        {
            State.LifeTick = State.Clock;
            SetFullBody(_spawnAnimation);
            if (_immobileTicks == 0 && Animations.Find(_spawnAnimation) is { } sequence)
            {
                _immobileTicks = (int)((sequence.Duration - CharacterAnimator.EndLead) * TickTime.PerSecond);
            }

            if (_immobileTicks > 0)
            {
                Core.Flags |= CharacterFlags.Immobile | CharacterFlags.Hidden;
            }

            World.PlaySound(World.WorldMatrix(Index).Translation, _spawnSound);
        }
        else
        {
            _immobileTicks = 0;
        }
    }

    /// <summary>
    /// The places around its own an appearing character tries, in order (101462A0): offsets
    /// {0, +s, −2s} on x and y and {0, +s/2, −s} on z for s = 4, 16, 64, z innermost, all but
    /// (0, 0, 0) — 78 of them.
    /// </summary>
    public static IEnumerable<Vector3> PlacesAround()
    {
        float[] across = [0, 1, -2];
        float[] up = [0, 0.5f, -1];
        for (var step = 4; step <= 64; step *= 4)
        {
            foreach (var x in across)
            {
                foreach (var y in across)
                {
                    foreach (var z in up)
                    {
                        if (x != 0 || y != 0 || z != 0)
                        {
                            yield return new Vector3(x, y, z) * step;
                        }
                    }
                }
            }
        }
    }

    // An NPC (101462A0): the first of the places around its own where its box fits; it moves there
    // unchecked.
    private bool PlaceNpc(ICharacterSide side, CharacterPhysicsType type)
    {
        var origin = World.WorldMatrix(Index).Translation;
        foreach (var offset in PlacesAround())
        {
            World.Physics.PlaceAt(Index, origin + offset);
            if (CharacterStep.SetPhysics(side, Index, ref State, ref _motion, type))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Remake (decisions.md 53): a coop partner left behind a one-way barrier is put beside the ally,
    /// searched for and waited for as a checkpoint's revival is, and flashes as a teleport does.
    /// </summary>
    internal void MoveBeside(int ally)
    {
        if (_mount != ObjectReference.None) { Dismount(); }
        // The ally's own spot is no place: the search starts there, as at an occupied checkpoint.
        PlaceAround(World.WorldMatrix(ally));
        State.PlacementRevision++;
        World.Physics.SetVelocity(Index, Vector3.Zero);
        State.Move = Vector3.Zero;
        World.Send(Index, new ObjectMessage(GameMessages.Teleported));
    }

    private void PlaceAtCheckpoint(in Matrix4x4 at)
    {
        // Р15: занятое место не отменяет восстановление; тот же поиск/ожидание, что при появлении игрока.
        if (!World.Physics.Place(Index, at)) { PlaceAround(at); }
        // Смена места сбрасывает старую голову предсказания, даже когда флаги физики не менялись.
        State.PlacementRevision++;
    }

    // The search of a player's appearance (PlacePlayer) from the matrix; with no place found it waits there.
    private void PlaceAround(in Matrix4x4 at)
    {
        var type = CharacterStep.PhysicsTypeOf(Core);
        var side = Side;
        CharacterStep.SetPhysics(side, Index, ref State, ref _motion, CharacterPhysicsType.Noclip);
        World.Physics.Place(Index, at);
        if (!PlacePlayer(side, type))
        {
            _placeOrigin = at.Translation; _placeType = type;
            _waitingForPlace = true; Core.Flags |= CharacterFlags.WaitSpawn;
            _checkpointImmuneUntil = int.MaxValue;
        }
    }

    // A player (#7; the stage 4 network plan, step 8): its own place if its box fits there, else
    // the first of the places around it (as an NPC's) that it could have walked to — nothing solid
    // between the start and the place at half its height — and where something holds it up within
    // MaxDrop below its feet, and its box fits. Other characters do not block the way, only the place.
    private bool PlacePlayer(ICharacterSide side, CharacterPhysicsType type)
    {
        var origin = World.WorldMatrix(Index).Translation;
        if (CharacterStep.SetPhysics(side, Index, ref State, ref _motion, type))
        {
            return true;
        }

        var middle = new Vector3(0, 0, State.Height);
        foreach (var offset in PlacesAround())
        {
            var place = origin + offset;
            if (Hits(origin + middle, place + middle) || !Hits(place + Vector3.UnitZ, place - new Vector3(0, 0, MaxDrop)))
            {
                continue;
            }

            World.Physics.PlaceAt(Index, place);
            if (CharacterStep.SetPhysics(side, Index, ref State, ref _motion, type))
            {
                return true;
            }
        }

        World.Physics.PlaceAt(Index, origin);
        return false;

        // A segment against the walls and the models, with information: without it a BSP's line is the
        // engine's test for a point placement, not a contact.
        bool Hits(Vector3 from, Vector3 to)
        {
            var info = CollisionInfo.Create();
            return World.Physics.IntersectLine(from, to, CollisionFlags.None, PlaceWalls, PlaceSolid, Index, true, ref info) && info.IsHit;
        }
    }

    private void Dismount()
    {
        var mount = World.Resolve(_mount);
        if (mount >= 0)
        {
            World.Send(mount, new ObjectMessage(GameMessages.SiegeUnmounted, Sender: Index));
        }

        ClearMount();
    }

    private void ClearMount()
    {
        _mount = ObjectReference.None;
        Core.Flags &= ~(CharacterFlags.Controlling | CharacterFlags.Immobile | CharacterFlags.Hidden);
        State.Opacity = 255;
    }

}
