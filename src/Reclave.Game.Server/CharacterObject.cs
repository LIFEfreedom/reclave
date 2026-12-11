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

/// <summary>
/// <c>character</c> (CWObject_Character, GameClasses.dll; analysis/gameplay/character.md,
/// physics.md §Персонаж): the body of a player or of an NPC, one class for both — a player's
/// records come from its client, an NPC's come from its AI. Its keys, its appearance (at once or on 0x100B), the tick —
/// counters, crouching by the last tick's buttons, the frame of control records and the physics of
/// <see cref="CharacterStep"/> —, damage, armour, damage factors and items, death
/// with the dead box and the wish to appear again (0x12F). What goes to clients is
/// <see cref="CharacterState"/>; the owner alone gets what its prediction reads.
/// </summary>
public sealed partial class CharacterObject : ServerObject<CharacterState>
{
    private RpgFactory? _rpgFactory;
    private RpgChar? _rpg;
    private AiCore? _brain;
    /// <summary>Серверные ключи ИИ; конфигурация не входит в реплицируемое состояние.</summary>
    public AiConfiguration Ai { get; } = new();
    public AiCore Brain => _brain ??= new(this);
    public bool AiStealth { get; private set; }
    // GC:100A8B40: занятость экипированной цели включает замах, перезарядку и смену оружия.
    internal bool AiAttackActive => Rpg.Inventories[0].Equipped is not null && Rpg.Attribute("wait").Current != 0;
    internal bool AiMeleeAttack => Rpg.Inventories[0].Equipped is RpgMelee;
    internal bool AiCloseAttack => Rpg.Inventories[0].Equipped is { } item && (item.Flags & RpgItemFlags.NoViewModel) != 0;
    protected override void OnDestroy()
    // GW100B7230 → Character vtable+0x60 — пустой teardown. ON_DIE вызывает Die,
    // иначе простая замена NPC уничтожает сменщика (исходный SE2_Spawn, #91).
    { ResetCutsceneSkip(restoreFade: true); _brain?.Release(); base.OnDestroy(); }

    /// <summary>The player slot, −1 for an NPC.</summary>
    public int PlayerNumber => State.PlayerNumber;


    /// <summary>
    /// A waiting player tries its place again — where it was put, then around it — and appears when
    /// it finds one; the game object asks every tick, whatever records the player sends. True when it
    /// stands.
    /// </summary>
    public bool TryPlace()
    {
        if (!_waitingForPlace)
        {
            return true;
        }

        World.Physics.PlaceAt(Index, _placeOrigin);
        if (!PlacePlayer(Side, _placeType))
        {
            return false;
        }

        _waitingForPlace = false;
        Core.Flags &= ~CharacterFlags.WaitSpawn;
        if (_checkpointImmuneUntil == int.MaxValue)
        {
            _checkpointImmuneUntil = State.Clock + 4;
            State.PlacementRevision++;
        }
        else { Appear(); }
        return true;
    }

    protected override void ClientNeeds(List<int> objects)
    {
        if (World[State.CutsceneTarget] is { IsDestroyed: false } camera && camera.Generation == State.CutsceneGeneration) { objects.Add(camera.Index); }
        var mount = World.Resolve(_mount);
        if (mount > 0)
        {
            objects.Add(mount);
        }
    }


    /// <summary>DIALOGUE: the file of its voice lines (Dialogues\&lt;name&gt;.xrg).</summary>
    public string Dialogue { get; private set; } = "";

    public bool IsSpectator => ClassName.Equals("Spectator", StringComparison.OrdinalIgnoreCase)
        || ClassName.Equals("SpectatorIntermission", StringComparison.OrdinalIgnoreCase) || (Core.Flags & CharacterFlags.Spectator) != 0;

    /// <summary>The server-only characteristics and inventories of this character.</summary>
    public RpgChar Rpg => _rpg ?? throw new InvalidOperationException("The character's RPG object has not been created yet.");

    /// <summary>An NPC's AI is awake: it ticks. A player's character always ticks.</summary>
    public bool IsAwake => Brain.Active;

    /// <summary>
    /// Радиус пробуждения: явно заданный AI_ACTIVATIONRANGE или максимум дальностей и 1024.
    /// Повторный Init сохраняет ключ (Р15; исходный 100A9800 перетирает его).
    /// </summary>
    public float ActivationRange => Ai.ActivationRange;

    // The side the shared step runs on: one per world.
    private ICharacterSide Side => World.Service(static world => new ServerCharacterSide(world));

    private RpgFactory RpgFactory => _rpgFactory ??= new RpgFactory(World.Files.RpgTemplates, World.Log);

    /// <summary>The owner (flag 0x20 for its client) gets the whole state, the others without its input.</summary>
    public override CharacterState StateFor(ObjectFlags clientFlags)
    {
        var state = (clientFlags & ObjectFlags.HighPrecision) != 0 ? State : State.ForOthers();
        state.AllySide = AllySide(Camp);
        return state;
    }

    /// <summary>
    /// Ремейк: сторона для подсветки союзников клиентом (<see cref="CharacterState.AllySide"/>) по
    /// <paramref name="camp"/> — тому, за кого персонаж воюет (<see cref="Camp"/>). В режимах — команда записи игрока
    /// (<see cref="MatchRules.AllySide"/>: в DM своей стороны нет, там у всех команда −4); иначе
    /// TEAM 0…126 — сторона TEAM + 1 (Свет — команда 0, Тьма — 1, у игроков и NPC одна; спутник — в
    /// команде призвавшего).
    /// Отрицательные команды (−1 «ничья», −2/−3 нейтральные, −4 враг всех) стороны не дают.
    /// </summary>
    internal byte AllySide(CharacterObject camp)
    {
        if (World[ServerWorld.GameObjectIndex] is GameObject { Match: { } match } game && game.RecordOfObject(camp.Index) is { } record)
        {
            return match.AllySide(record) is >= 0 and < 0x7F and var team ? (byte)(0x80 + team) : (byte)0;
        }

        return camp.Team is >= 0 and < 0x7F ? (byte)(camp.Team + 1) : (byte)0;
    }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write((int)_keyFlags); writer.Write(_team); writer.Write(Coins); writer.Write(AiStealth);
        writer.Write(_immune); writer.Write(_forced); writer.Write(_forcedStart);
        writer.Write(_checkpointImmuneUntil);
        writer.Write(_immobileTicks); writer.Write(_respawnDelay); writer.Write(_stunTicks); writer.Write(_painPause);
        writer.Write(_deadBoxPending); writer.Write((int)_lastItemButtons); writer.Write(_secondaryPressUsedHint);
        writer.Write(_useHintTick); writer.Write(_useTarget); Item(_useItem); Item(_melee);
        Item(_potionUse); Item(_potionWaiting); Item(_potionRestore); writer.Write(_potionStage); writer.Write(_potionStageTick); writer.Write(_potionWasEquipped);
        foreach (var value in new[] { _meleeAttack, _meleeAnimation, _meleeCombo, _meleeNext, _meleeComboStart,
            _meleePreviousTick, _meleeCharacterDelay, _meleeTriggerDelay, _meleeWorldDelay }) { writer.Write(value); }
        writer.Write(_meleeEventCursor); writer.Write(_meleeWindow); writer.Write(_meleeRequested);
        foreach (var value in new[] { _meleePrevious.M11, _meleePrevious.M12, _meleePrevious.M13, _meleePrevious.M14,
            _meleePrevious.M21, _meleePrevious.M22, _meleePrevious.M23, _meleePrevious.M24,
            _meleePrevious.M31, _meleePrevious.M32, _meleePrevious.M33, _meleePrevious.M34,
            _meleePrevious.M41, _meleePrevious.M42, _meleePrevious.M43, _meleePrevious.M44 }) { writer.Write(value); }
        Item(_heldWeapon); Item(_pendingWeapon); writer.Write(_bowAnimation); writer.Write(_bowAnimationEnd); writer.Write((byte)_bowStage);
        writer.Write(_weaponAfterReload);
        writer.Write(_summonCompanion); writer.Write(_weaponStarted); writer.Write(_weaponFireTick); writer.Write(_weaponFraction);
        Reference(_aimTarget); writer.Write(_aimHitCode.HasValue); if (_aimHitCode is { } hit) { writer.Write(hit); }
        Reference(_staffShield); writer.Write(_staffManaTick); writer.Write(_staffIdleTicks); writer.Write(_darkZoneTime);
        writer.Write(_companions.Count);
        foreach (var companion in _companions) { Reference(companion.Reference); Item(companion.Weapon); }
        writer.Write(_timeoutTick);
        Reference(_mount); writer.Write(_waitingForPlace); AiCore.WritePoint(writer, _placeOrigin); writer.Write((int)_placeType);
        writer.Write(_aiControlTick); writer.Write(_aiControlWorld); writer.Write(LastLine.Line); writer.Write(LastLine.Tick);
        writer.Write(CutsceneSkipTick);
        writer.Write(_cutsceneStartTick); Reference(_pendingCutsceneCamera);
        _animator.WriteSimulationState(writer);

        void Reference(ObjectReference reference) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        void Item(RpgItem? item)
        {
            writer.Write(item is not null); if (item is null) { return; }
            var slot = item.ItemType >> 8;
            writer.Write(item.Name); writer.Write(item.ItemType);
            writer.Write((uint)slot < Rpg.Inventories.Length ? Rpg.Inventories[slot].IndexOf(item) : -1);
            item.WriteSimulationState(writer);
        }
    }

    /// <summary>The last voice line asked for and the tick it was asked at, −1 for none.</summary>
    public (int Line, int Tick) LastLine { get; private set; } = (-1, 0);

    /// <summary>The net message of a voice line (slot 0x21 → 200, 1014BA10): its type, then the sound as an int16.</summary>
    [WireFormat]
    public const byte VoiceMessage = 0x23;

    /// <summary>
    /// A voice line of its dialogue (PlayDialogue, 101630B0): the line's sound goes to the clients as
    /// the character's voice (0x23 with the sound, 1014BA10), heard from its head; a line with a text
    /// is the subtitle of the moment. A line the dialogue lacks says
    /// nothing, as a character without a dialogue does.
    /// </summary>
    [WireFormat]
    public void PlayDialogue(int line)
    {
        LastLine = (line, World.Tick);
        var item = Dialogue.Length == 0 ? null : World.Files.GetDialogue(Dialogue)?.Find(line);
        if (item is null)
        {
            World.Log?.Invoke($"Dialogue {Dialogue}: отсутствует пункт {line} (объект {Index}).");
            return;
        }
        if (item.Text.Length > 0) { State.SubtitleLine = (short)line; State.SubtitleTick = World.Tick; }
        if (item.Sound.Length == 0) { return; }
        var sound = World.SoundNumber(item.Sound);
        World.SendNetMessage(Index, [VoiceMessage, (byte)sound, (byte)(sound >> 8)]);
    }

    protected override void OnCreate()
    {
        base.OnCreate();
        State = CharacterState.Default;

        // The own tick starts at the world's, the walk cycle at a phase of its own (10147440; the
        // original's rand() is the world's generator here).
        State.Clock = World.Tick;
        State.WalkPhase = (byte)World.Random(256);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "PLAYERNR":
                State.PlayerNumber = (short)KeyFlags.Number(value);
                return true;
            case "PHYS_WIDTH":
                State.Width = KeyByte(value);
                return true;
            case "PHYS_HEIGHT":
                State.Height = KeyByte(value);
                return true;
            case "PHYS_HEIGHT_CROUCH":
                State.CrouchHeight = KeyByte(value);
                return true;
            case "PHYS_DEAD_RADIUS":
                State.DeadRadius = KeyByte(value);
                return true;
            case "PHYS_SWIM_HEIGHT":
                State.SwimHeight = ObjectPlacement.ParseFloat(value);
                return true;
            case "PHYS_FRICTION":
                Core.Friction = ObjectPlacement.ParseFloat(value);
                return true;
            case "PHYS_STEPSIZE":
                Core.StepSize = ObjectPlacement.ParseFloat(value);
                return true;
            case "SPEED_FORWARD":
            case "PHYS_SPEEDFORWARD": // a level's typo, read as meant (Р15)
                State.SpeedForward = ObjectPlacement.ParseFloat(value);
                State.SpeedSide = State.SpeedForward * 0.875f;
                return true;
            case "SPEED_UP":
                State.SpeedUp = ObjectPlacement.ParseFloat(value);
                return true;
            case "SPEED_JUMP":
                State.SpeedJump = ObjectPlacement.ParseFloat(value);
                return true;
            case "TEAM":
                _team = KeyFlags.Number(value);
                return true;
            case "MAXTARGETINGDISTANCE":
                _maxTargetingDistance = ObjectPlacement.ParseFloat(value);
                return true;
            case "FLAGS":
                _keyFlags = (CharacterKeyFlags)KeyFlags.Parse(value, CharacterKeyFlagNames.Names);
                return true;
            case "RPGOBJECT":
                _rpg = RpgFactory.Create(node) as RpgChar;
                return true;
            case "DIALOGUE":
                Dialogue = value;
                State.Dialogue = value.Length == 0 ? (ushort)0 : (ushort)World.Resources.GetOrAdd("DLG:" + value);
                return true;
            case "ANIMLIST":
                AnimationList = value;
                State.AnimationList = value.Length == 0 ? (ushort)0 : (ushort)World.Resources.GetOrAdd("ANL:" + value);
                return true;
            case "HIDEWHENDEAD":
                _hideWhenDead = KeyFlags.Number(value) != 0;
                return true;
            case "SPAWN_ANIM":
                _spawnAnimation = AnimationReferences.Parse(World.Resources, value);
                return true;
            case "DEATHANIMS":
                _deathAnimations = [.. value.Split(',').Select(part => AnimationReferences.Parse(World.Resources, part))];
                return true;
            case "FORCEANIM":
                _forced = AnimationReferences.Parse(World.Resources, value);
                return true;
            case "DUMMYSEQUENCE":
                _forced = KeyFlags.Number(value);
                return true;
            case "FORCEANIMSTARTTIME":
                _forcedStart = KeyFlags.Ticks(value);
                return true;
            case "RENDER_FIRST_ONLY":
                State.RenderFirstOnly = KeyFlags.Number(value) != 0;
                return true;
            case "SPAWN_DURATION":
                _immobileTicks = KeyFlags.Ticks(value);
                return true;
            case "SPAWN_SOUND":
                _spawnSound = World.SoundNumber(value);
                return true;
            case "TELEPORT_SOUND":
                _teleportSound = World.SoundNumber(value);
                return true;
            case "CAMERA_STAND_HEAD_OFFSET":
                State.CameraStandHead = ObjectPlacement.ParseVector(value);
                return true;
            case "CAMERA_CROUCH_HEAD_OFFSET":
                State.CameraCrouchHead = ObjectPlacement.ParseVector(value);
                return true;
            case "CAMERA_BEHIND_HEAD_OFFSET":
                State.CameraBehindHead = ObjectPlacement.ParseVector(value);
                return true;
            case "CAMERA_SHOULDER_OFFSET":
                State.CameraShoulder = ObjectPlacement.ParseVector(value);
                return true;
            case "CAMERA_FADE_OFFSET":
                State.CameraFade = ObjectPlacement.ParseFloat(value);
                return true;
            case "PHYS_GHOST":
                SetFlag(CharacterFlags.Ghost, KeyFlags.Number(value) != 0);
                return true;
            case "PHYS_NOGRAVITY":
                SetFlag(CharacterFlags.NoGravity, KeyFlags.Number(value) != 0);
                return true;
            case "PHYS_FLYER":
                State.Options = KeyFlags.Number(value) != 0 ? State.Options | CharacterOptions.Flyer : State.Options & ~CharacterOptions.Flyer;
                return true;
            case "PHYS_IMMUNE":
                // 10147860 sets the byte for 1 only and never clears it.
                _immune |= KeyFlags.Number(value) == 1;
                return true;
            case "AI_ONSTART_IMMUNE":
                // The AI core's key sends its owner 0x100D(1) when read (100B02E0).
                Ai.Evaluate(key, value);
                _immune = true;
                return true;

            // До подключения такта ядра сохраняем действующее пробуждение заглушки.
            case "AI_ACTIVATED":
                Ai.Evaluate(key, value);
                if (KeyFlags.Number(value) != 0) { Brain.Wake(); }
                return true;

            // The effects and tables of later stages, the keys only precached, the physical ones
            // nobody reads and the campaign's CHARACTER.
            case "SPAWN_EFFECT_CENTER":
                _spawnEffectCenter = value;
                return true;
            case "SPAWN_EFFECT_GROUND":
                _spawnEffectGround = value;
                return true;
            case "TIMEOUT_SOUND":
                _timeoutSound = World.SoundNumber(value);
                return true;
            case "TIMEOUT_EFFECT_CENTER":
                _timeoutEffectCenter = value;
                return true;
            case "TIMEOUT_EFFECT_GROUND":
                _timeoutEffectGround = value;
                return true;
            case "TELEPORT_EFFECT":
                _teleportEffect = value;
                return true;
            case "DAMAGE_EFFECT":
                _damageEffect = value;
                return true;
            case "DEATH_EFFECT":
                _deathEffect = value;
                return true;
            case "LIPSYNC_LIMITS":
                var limits = value.Split(',');
                if (limits.Length >= 2)
                {
                    State.JawBase = unchecked((sbyte)KeyFlags.Number(limits[0]));
                    State.JawScale = unchecked((sbyte)KeyFlags.Number(limits[1]));
                }
                return true;
            case "NO_SHADOW":
                State.Options = KeyFlags.Number(value) == 1 ? State.Options | CharacterOptions.NoShadow : State.Options & ~CharacterOptions.NoShadow;
                return true;
            case "BLOOD_COLOR":
            case "CAMERA_FACE_OFFSET":
            case "SHOW_MANA":
            case "HIGHTEXRES":
            case "CHARACTER":
            case "PHYS_MASS":
            case "PHYS_DENSITY":
            case "PHYS_MEDIUMRESIST":
                return true;
            case "ABILITY_STEALTH":
                AiStealth = KeyFlags.Number(value) != 0;
                return true;
            case "DROPITEM":
                _dropItem = value;
                return true;
        }

        if (key.StartsWith("DAMAGE_FACTOR_", StringComparison.Ordinal))
        {
            var part = FactorIndex(key[14..], ["TORSO", "ARMS", "LEGS", "HEAD", "OTHER"]);
            if (key == "DAMAGE_FACTOR_SKIN")
            {
                part = 0;
            }

            if (part >= 0)
            {
                ReadFactor(value, _damageFactors[part], readBase: true);
            }

            return true;
        }

        if (key.StartsWith("PROTECTION_FACTOR_", StringComparison.Ordinal))
        {
            var armour = FactorIndex(key[18..], ["SKIN", "CLOTH", "LEATHER", "CHAIN", "PLATE", "OTHER"]);
            if (armour >= 0)
            {
                ReadFactor(value, _protectionFactors[armour], readBase: false);
            }

            return true;
        }

        if (Ai.Evaluate(key, value, World.NamePrefix)) { return true; }

        if (key.StartsWith("SOUND_", StringComparison.Ordinal)
            || key.StartsWith("WATER", StringComparison.Ordinal))
        {
            return true;
        }

        return ModelKeys.Evaluate(this, key, node) || base.OnEvalKey(key, node);
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        // Золото DROPITEM входит в максимум до начала миссии, включая врагов с WaitSpawn.
        if (_dropItem is { Length: > 0 } name && RpgFactory.Create(name) is RpgCoin coin)
        { World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(0x139, coin.Coins, Sender: Index)); }
    }

    /// <summary>The creation's parameter is the player slot (101461D0).</summary>
    protected override void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
        if (parameters.Length > 0)
        {
            State.PlayerNumber = (short)parameters[0];
        }
    }

    /// <summary>
    /// All keys are read (10146D70): health from RPGOBJECT (100 by default), options from FLAGS; a
    /// character waiting for its spawn is hidden — dead and noclip without a box — until 0x100B,
    /// any other appears now.
    /// </summary>
    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        // В кооперативе события общие; локальный OPTIONS каждого клиента управляет показом.
        _keyFlags |= CharacterKeyFlags.DamageNumbers;
        _rpg ??= (RpgChar)RpgFactory.Create("char")!;
        SyncHealthFromRpg();
        if (State.CutsceneTarget > 0 && (World[State.CutsceneTarget] is not { IsDestroyed: false } camera || camera.Generation != State.CutsceneGeneration))
        { World.Send(Index, new ObjectMessage(GameMessages.CutsceneCamera)); }
        // GC1015FEC0/1015FFF0 вызывает общее появление GC101462A0 с типом 5, без FinishEvalKeys героя.
        if (IsSpectator)
        {
            Spawn(CharacterPhysicsType.Spectator);
            if (ClassName.Equals("SpectatorIntermission", StringComparison.OrdinalIgnoreCase))
            { Core.Flags |= CharacterFlags.Immobile | CharacterFlags.Hidden; }
            return;
        }
        Ai.Initialize(State.SpeedForward);
        if (World.WorldName.Equals("Ark_Moor_L", StringComparison.OrdinalIgnoreCase))
        {
            // Р15 (#91): таймер возвращает команду этому же личу через 7с;
            // исходное имя с лишней s длиннее допустимых 15 символов.
            if (Name == "INHOLICHFLYER3")
            { Ai.CorrectEvent("AI_EVENT_ON_INJURED", "0x110;InHoLichFlyer3ws;1;", "0x110;InHoLichFlyer3w;1;"); }
            // Смерть охранника разрешает именно первый ожидающий триггер двери4.
            if (Name == "HIDDENOGRE3")
            { Ai.CorrectEvent("AI_EVENT_ON_DIE", "0x100b;HidnDoor4Trg;0;", "0x100b;HiddnDoor4Trg;0;"); }
        }
        if (Core.Model0 == 0)
        {
            World.Log?.Invoke($"No model was set for character ({Name}, {ClassName})");
        }

        if ((_keyFlags & CharacterKeyFlags.NonPushable) != 0)
        {
            State.Options |= CharacterOptions.NonPushable;
        }

        if ((_keyFlags & CharacterKeyFlags.NoHud) != 0)
        {
            State.Options |= CharacterOptions.NoHud;
        }

        if ((_keyFlags & CharacterKeyFlags.WaitSpawn) != 0)
        {
            Core.Flags |= CharacterFlags.WaitSpawn | CharacterFlags.Dead | CharacterFlags.Noclip;
        }
        else
        {
            Spawn(CharacterPhysicsType.Standing);
        }
    }

    protected override void OnRefresh()
    {
        RefreshCutsceneStart();
        if (IsSpectator && !IsWaitingToSpawn && !_waitingForPlace)
        {
            // GC1015FE20: часы RPG и управление, без мозга, предметов и боевого обновления героя.
            State.Clock++;
            if (State.Clock > World.Tick || State.Clock < World.Tick - 64) { State.Clock = World.Tick; }
            CharacterStep.SetClockOffset(ref Core, State.Clock - World.Tick);
            Rpg.Tick();
            Control(Side);
            return;
        }
        if (IsWaitingToSpawn)
        {
            return;
        }

        var side = Side;
        if (_waitingForPlace)
        {
            // Its records do nothing meanwhile; the game's tick tries the place (TryPlace).
            return;
        }

        if (IsAiControlled)
        {
            if (PlayerNumber >= 0 && _aiControlTick == World.Tick && _aiControlWorld == World.WorldNumber) { return; }
            _aiControlTick = World.Tick; _aiControlWorld = World.WorldNumber;
            State.Clock = World.Tick;
            CharacterStep.SetClockOffset(ref Core, 0);
            if (!IsDead && !Brain.Refresh(passive: World.Resolve(_mount) >= 0))
            {
                return;
            }
        }
        else
        {
            if (!IsDead) { Brain.Refresh(passive: true); }
            State.Clock++;
            var ahead = State.Clock - World.Tick;
            if (ahead > 0 || ahead < -64)
            {
                State.Clock = World.Tick;
            }

            // How far it is behind goes to clients with the core (101524F0).
            CharacterStep.SetClockOffset(ref Core, State.Clock - World.Tick);
        }

        _darkZoneTime = Math.Max(0, _darkZoneTime - TickTime.Seconds);
        foreach (var inventory in Rpg.Inventories)
        {
            foreach (var item in inventory.Items)
            {
                if (item is RpgWeapon staff) { staff.TickLight(_darkZoneTime > 0); }
            }
            // GC:100CE5E0 → 100CC640 → 100C7420: контакт до уменьшения wait, без кнопки атаки.
            if (!IsDead && inventory.Equipped is RpgWeapon contact && contact.ClassName.Equals("spheredamage", StringComparison.OrdinalIgnoreCase))
            { FireSphere(contact); }
        }

        // GC:101505A0 → 1014F7C0: прицел запрашивается до RPG даже без атаки.
        if (IsAiControlled && !IsDead) { _ = AimMatrix(); }
        // GC:100CE5E0: the pending shot belongs to the inventory tick, which runs before the
        // wait decrement and the switch at wait == 0 below: the shot flies, then the switch.
        if (!IsDead) { FirePendingWeapon(); }
        var previousWeapon = Rpg.Inventories[0].Equipped;
        var previousAmmo = Rpg.Inventories[1].Equipped;
        if (Rpg.Tick())
        {
            if (previousWeapon is RpgWeapon previousBow && previousBow.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
                && (!ReferenceEquals(previousWeapon, Rpg.Inventories[0].Equipped) || !ReferenceEquals(previousAmmo, Rpg.Inventories[1].Equipped)))
            {
                _heldWeapon = _pendingWeapon = null;
                _bowStage = BowStage.None; _bowAnimationEnd = -1;
                if (previousAmmo is RpgAmmo arrows) { arrows.Refill(); }
                previousBow.Deactivate(Rpg);
            }
            Equip();
            CharacterStep.UpdateItemStance(ref Core, State);
        }

        TickPotionUse();
        if (!IsDead) { DrinkWaitingPotion(); }
        SyncHealthFromRpg();
        State.WeaponLight = Rpg.Inventories[0].Equipped?.Light ?? 0;
        State.ShieldLight = Rpg.Inventories[1].Equipped?.Light ?? 0;
        SetFlag(CharacterFlags.Waiting, State.PlayerNumber >= 0 && Rpg.Attribute("wait").Current > 0);
        if (State.CutsceneTarget > 0 && (World[State.CutsceneTarget] is not { IsDestroyed: false } camera || camera.Generation != State.CutsceneGeneration))
        { World.Send(Index, new ObjectMessage(GameMessages.CutsceneCamera)); }
        // GC:101505A0: длительность по последнему касанию; перерыв до пяти тактов допустим.
        if (State.FleeTick > 0)
        {
            if (State.FleeLast - State.FleeTick >= 120)
            {
                World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(0x128, 3, Sender: Index));
                State.FleeTick = State.FleeLast = 0;
            }
            else if (State.FleeLast < State.Clock - 5) { State.FleeTick = State.FleeLast = 0; }
        }
        if (_deadBoxPending)
        {
            // The box of the type takes the type's bits only: a body hidden at death stays hidden
            // (1014FC80 hides it after its one try, the retry is the remake's, Р15).
            _deadBoxPending = !CharacterStep.SetPhysics(side, Index, ref State, ref _motion, CharacterPhysicsType.Dead);
            if (!_deadBoxPending && _hideWhenDead)
            {
                Core.Flags |= CharacterFlags.Noclip;
            }
        }

        if (State.PlayerNumber < 0 && IsDead)
        {
            Control(side);
            if (State.LifeTick > 0 && State.LifeTick <= State.Clock)
            {
                World.Destroy(Index);
            }

            return;
        }

        if (_timeoutTick > 0 && State.Clock >= _timeoutTick)
        {
            TimeOut();
            return;
        }

        State.Options = IsAiControlled ? State.Options | CharacterOptions.RawInput : State.Options & ~CharacterOptions.RawInput;
        if (State.PlayerNumber < 0 && _immobileTicks > 0 && --_immobileTicks == 0)
        {
            Core.Flags &= ~(CharacterFlags.Immobile | CharacterFlags.Hidden);
        }

        if (_painPause > 0)
        {
            _painPause--;
        }

        if (_stunTicks > 0 && --_stunTicks == 0)
        {
            State.Options &= ~CharacterOptions.Pain;
        }

        CharacterStep.Counters(side, Index, ref State, ref _motion);
        if (IsDead)
        {
            if (_respawnDelay > 0)
            {
                _respawnDelay--;
            }
            else if ((State.Buttons & ControlButtons.Attack) != 0)
            {
                World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.RespawnRequest, State.PlayerNumber, 0, Index));
                return;
            }

            // The body's spin dies away.
            var motion = World.Physics.GetMotion(Index);
            World.Physics.SetRotationVelocity(Index, motion.RotationAxis, Math.Clamp(Core.RotationSpeed * 0.9f, -0.0099999998f, 0.0099999998f));
        }
        else if ((Core.Flags & CharacterFlags.Noclip) == 0)
        {
            CharacterStep.SetPhysics(side, Index, ref State, ref _motion, (State.Buttons & ControlButtons.Crouch) != 0 ? CharacterPhysicsType.Crouching : CharacterPhysicsType.Standing);
        }

        // The animation of the tick (10139C00, 10139C80) at the character's own tick: the body's
        // heading goes to clients in Anim1.
        ForceAnimation();
        _animator.Tick(Animations, ref Core, ref State, new AnimationInput(State.Clock, Core.Velocity, _motion.Look, State.PlayerNumber >= 0), server: true);
        Core.Anim1 = CharacterAnimator.WordOf(_animator.BodyYaw);
        TickMelee();
        State.SniperZoomReady = Rpg.Attribute("wait").Current == 0 && ActiveUseHint() is null;
        Control(side);
        UpdateAimTarget();
        if (!IsDead)
        {
            UseItems();
            TickWeapons();
            TickStaff();
            PruneCompanions();
            if (State.Health <= 0)
            {
                Die(-1, DamageType.None);
            }
        }
        // Зарядка и выстрел меняют боеприпас после раннего обновления характеристик.
        SyncLoadedArrows();
        SyncHud();
    }

    /// <summary>Сообщения персонажа (10152EE0); остальные обрабатывает базовый объект.</summary>
    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code is GameMessages.AiImpulse or 0x6002 or 0x6013 or 0x6014 or 0x6018 or 0x6300 or 0x6400 or 0x6401)
        { return Brain.Message(message) ? 1 : 0; }
        switch (message.Code)
        {
            case GameMessages.RpgQuery:
                if (message.Data is not System.Runtime.CompilerServices.StrongBox<RpgObject?> rpg) { return 0; }
                rpg.Value = _rpg;
                return _rpg is null ? 0 : 1;
            case GameMessages.StartInGameCutscene:
                return StartInGameCutscene(unchecked((short)message.Sender)) ? 1 : 0;
            case GameMessages.EndInGameCutscene:
                return World[ServerWorld.GameObjectIndex] is GameObject cutsceneGame && cutsceneGame.EndInGameCutscene(this) ? 1 : 0;
            case GameMessages.ResetCutsceneSkip:
                ResetCutsceneSkip(); return 1;
            case GameMessages.AiControl:
                Brain.ClearScript();
                SetFlag(CharacterFlags.AiControlled, message.Param0 == 1);
                State.Move = Vector3.Zero; State.Buttons = 0;
                if (message.Param0 == 1) { Brain.Wake(); }
                return 1;
            case GameMessages.Possess:
                return World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.PossessionRequest,
                    PlayerNumber, message.Param0, Index, Data: message.Data));
            case ObjectMessages.GetWorldMatrix when World.Resolve(_mount) is var mount and >= 0:
                return World.Send(mount, message);
            case ObjectMessages.GetWorldMatrix when message.Data is System.Runtime.CompilerServices.StrongBox<Matrix4x4> eye:
                if (State.CutsceneTarget != Index && World[State.CutsceneTarget] is { IsDestroyed: false } camera
                    && camera.Generation == State.CutsceneGeneration && World.Send(camera.Index, message) != 0) { return 1; }
                // Its eye (10152EE0): the world matrix and the head's offset, standing or crouching (the
                // client's camera smooths the change, 1013D4E0; the server takes the offset as it is).
                eye.Value = World.WorldMatrix(Index);
                eye.Value.Translation += (Core.Flags & CharacterFlags.Crouching) != 0 ? State.CameraCrouchHead : State.CameraStandHead;
                return 1;
            case GameMessages.CutsceneCamera:
                _cutsceneStartTick = -1; _pendingCutsceneCamera = ObjectReference.None;
                ResetCutsceneSkip();
                State.CutsceneTarget = 0; State.CutsceneGeneration = 0; State.CutsceneMode = 0;
                if (message.Param0 > 0 && message.Param0 != Index && World[message.Param0] is { IsDestroyed: false } requestedCamera)
                { State.CutsceneTarget = (ushort)requestedCamera.Index; State.CutsceneGeneration = requestedCamera.Generation; }
                else if (message.Param0 < 0) { State.CutsceneMode = unchecked((byte)-message.Param0); }
                SetFlag(CharacterFlags.CutsceneCamera, State.CutsceneTarget > 0 || message.Param0 < 0);
                State.CutsceneTick = World.Tick;
                State.Move = Vector3.Zero; State.Buttons = 0;
                return 1;
            case GameMessages.WaitSpawn when IsWaitingToSpawn && message.Param0 >= 0:
                Spawn(CharacterPhysicsType.Standing);
                return 1;
            case GameMessages.Mount:
                var requestedMount = message.Param0;
                if (requestedMount <= 0 && World.Resolve(_mount) < 0)
                {
                    return 0;
                }

                if (World.Resolve(_mount) == requestedMount)
                {
                    return 1;
                }

                Dismount();
                if (requestedMount <= 0 || World[requestedMount] is null
                    || World.Send(requestedMount, new ObjectMessage(GameMessages.SiegeMounted, Sender: Index)) == 0)
                {
                    return 0;
                }

                _mount = World.Reference(requestedMount);
                Core.Flags |= CharacterFlags.Controlling | CharacterFlags.Immobile | CharacterFlags.Hidden;
                return 1;
            case GameMessages.SiegeUnmounted when World.Resolve(_mount) == message.Sender:
                ClearMount();
                return 1;
            case GameMessages.Opacity:
                // A byte, as the original: 0x1018 255 is a whole character, not 1/256 of one.
                State.Opacity = unchecked((byte)message.Param0);
                return 1;
            case GameMessages.Damage when message.Data is DamageInfo damage:
                return Damage(damage, message.Sender);
            case GameMessages.RadiusDamage when message.Data is RadiusDamageInfo radiusDamage:
                return EffectArea.Damage(World, Index, radiusDamage, message.Sender) is { } radial
                    ? Damage(radial, message.Sender)
                    : 0;
            case GameMessages.CameraShake:
                Shake(message.Data);
                return 1;
            case GameMessages.HudText:
                if (World.PlayerOfObject(Index) is null) { return 0; }
                SetPickupText(unchecked((ushort)message.Param0), unchecked((byte)message.Param1), message.Data is int parameter ? parameter : 0);
                return 1;
            case GameMessages.AttachModel when message.Data is AttachModelRequest attach:
                return attach.Type >= 2 && (attach.Node >= 20 || Math.Abs(attach.HitCode) % 10 == 3) ? 0 : 1;
            case GameMessages.AimTarget:
                return World.Resolve(_aimTarget);
            case GameMessages.Telefrag:
                if (message.Sender == Index)
                {
                    return 0;
                }

                Rpg.Attribute("health").Current = -999;
                Rpg.Attribute("pain").Current = 50;
                SyncHealthFromRpg();
                Die(message.Sender, DamageType.None);
                return 1;
            case GameMessages.Teleported:
                State.PlacementRevision++;
                CreateEffect(_teleportEffect, World.WorldMatrix(Index), Index);
                World.PlaySound(World.WorldMatrix(Index).Translation, _teleportSound);
                return 1;
            case GameMessages.TeleportTo when message.Data is string { Length: > 0 } name:
                if (World.FindRandom(name) is { } destination && World.Physics.Place(Index, World.WorldMatrix(destination.Index)))
                { State.PlacementRevision++; return 1; }
                return base.OnMessage(message);
            case GameMessages.SetTeam:
                _team = message.Param0;
                foreach (var character in World.Objects.OfType<CharacterObject>()) { character._brain?.Knowledge.RelationsChanged(); }
                return 1;
            case GameMessages.SetCharacterFlags:
                Core.Flags = ~(ObjectFlags)message.Param1 & (Core.Flags | (ObjectFlags)message.Param0);
                return 1;
            case GameMessages.CharacterClock:
                return State.Clock;
            case GameMessages.CompanionDuration when message.Param0 > 0:
                _timeoutTick = State.Clock + message.Param0;
                return 1;
            case GameMessages.IsDead:
                return IsDead ? 1 : 0;
            case GameMessages.Immortal:
                _immune = message.Param0 == 1;
                return 1;
            case GameMessages.Flight:
                var flying = message.Param0 == 1;
                State.Options = flying ? State.Options | CharacterOptions.Flyer : State.Options & ~CharacterOptions.Flyer;
                SetFlag(CharacterFlags.NoGravity, flying);
                return 1;
            case GameMessages.NoForward:
                State.NoForward = message.Param0 / 65536f;
                State.Zoom = message.Param1 / 65536f;
                return 1;
            case GameMessages.MoveModifiers:
                State.MoveOffset = message.Param0 / 65536f;
                State.MoveScale = message.Param1 / 65536f;
                return 1;
            case GameMessages.Ghost:
                SetFlag(CharacterFlags.Ghost, message.Param0 == 1);
                return IsWaitingToSpawn || CharacterStep.SetPhysics(Side, Index, ref State, ref _motion, CharacterStep.PhysicsTypeOf(Core), force: true) ? 1 : 0;
            case GameMessages.ScriptedAnimation:
                _forced = message.Param0;
                return 1;
            case GameMessages.UseHint:
                var requested = message.Data as string;
                requested = string.IsNullOrWhiteSpace(requested) ? "use_generic" : requested.Trim();
                _useItem = Rpg.Inventories[1].Items.FirstOrDefault(item => item.Name.Equals(requested, StringComparison.OrdinalIgnoreCase));
                _useTarget = message.Sender;
                _useHintTick = World.Tick;
                return _useItem is null ? 0 : 1;
            case GameMessages.AddCoins:
                var coinsBefore = Coins;
                var coins = (long)coinsBefore + message.Param0;
                if (World[ServerWorld.GameObjectIndex] is GameObject { Campaign: not null } game)
                { coins = Math.Min(coins, game.State.CoinLimit); }
                Coins = (int)Math.Clamp(coins, int.MinValue, int.MaxValue);
                // Remake, coop statistics (decisions.md 50): what this hero put into the purse.
                (World[ServerWorld.GameObjectIndex] as GameObject)?.RecordCoopCoins(Index, (long)Coins - coinsBefore);
                State.HudCoins = Coins;
                return 1;
            case GameMessages.FleeZone:
                if (World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(133)) == 2)
                { if (State.FleeTick == 0) { State.FleeTick = State.Clock; } State.FleeLast = State.Clock; }
                return 1;
            case GameMessages.DarkZone:
                _darkZoneTime = 0.1f;
                return 1;
            case 310 when message.Data is string pickupText:
                SetPickupText(pickupText, message.Param0);
                return 1;
            case 309 when message.Data is System.Runtime.CompilerServices.StrongBox<string> label:
                label.Value = World.PlayerOfObject(Index)?.Variables.GetValueOrDefault("NAME") ?? "§LCHAR_" + TemplateName;
                return (int)(255 * Math.Clamp(State.Health / (float)Math.Max(1, (int)State.MaxHealth), 0, 1));
            case GameMessages.Heal:
                var health = Rpg.Attribute("health");
                if (health.Current >= Rpg.Attribute("maxhealth").Current)
                {
                    return 0;
                }

                health.Current = Math.Min(Rpg.Attribute("maxhealth").Current, health.Current + message.Param0);
                SyncHealthFromRpg();
                return 1;
            case GameMessages.ChangeItem or GameMessages.CampaignGiveItem or GameMessages.CampaignRemoveItem when message.Data is string { Length: > 0 } itemName:
                if (message.Code == GameMessages.CampaignRemoveItem || message.Param0 < 0)
                {
                    var removed = Rpg.RemoveItem(itemName);
                    if (removed is not null)
                    {
                        Equip();
                    }

                    return removed is null ? 0 : 1;
                }

                if (RpgFactory.Create(itemName) is not RpgItem item)
                {
                    return 0;
                }
                if (message.Code == GameMessages.CampaignGiveItem && message.Param0 == 0 && Rpg.FindItem(item.ItemType) is { } previous)
                { Rpg.RemoveItem(previous); }
                if (!Rpg.GiveItem(item).Accepted) { return 0; }
                if (message.Code == GameMessages.CampaignGiveItem && message.Param1 != 0)
                { Rpg.Select(item.ItemType >> 8, item.ItemType, forced: true); }
                Equip();
                return 1;
            case GameMessages.CharacterTeam:
                return _team;
            case GameMessages.NamedCharacterAnimation when message.Data is string namedAnimation:
                SetFullBody(AnimationReferences.Parse(World.Resources, namedAnimation));
                Core.AnimationTick = State.Clock - message.Param0 * 0.02f;
                return 1;
            case GameMessages.CharacterAnimation:
                var animation = message.Param0;
                var sequence = Animations.Find(animation);
                if (sequence is null)
                {
                    return 0;
                }

                if ((message.Param1 & 1) != 0)
                {
                    SetFullBody(animation);
                }
                else
                {
                    CharacterStep.Replace(State.Clock, ref State, animation);
                }

                var duration = Math.Max(1, (int)(sequence.Duration * TickTime.PerSecond / Math.Max(0.01f, State.AnimationTimeScale)));
                if ((message.Param1 & 2) != 0)
                {
                    Rpg.Attribute("wait").Current = duration;
                }

                return duration;
            case GameMessages.CharacterSound:
                PlayDialogue(message.Param0);
                return 1;
            case GameMessages.Stun:
                if (message.Param0 > 0) { State.ServerImpactTick = World.Tick; }
                _stunTicks = Math.Max(_stunTicks, message.Param0);
                Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, message.Param0);
                if (State.PlayerNumber < 0 && _stunTicks > 0)
                {
                    State.Options |= CharacterOptions.Pain;
                }

                return 1;
            case GameMessages.SetWait:
                Rpg.Attribute("wait").Current = message.Param0 == -1 ? 10000 : Math.Max(0, message.Param0);
                return 1;
            case GameMessages.Skill when message.Data is string { Length: > 0 } skill:
                return Rpg.Skill(skill);
            case GameMessages.Interrupt:
                Rpg.DeactivateEquipped(0);
                Rpg.DeactivateEquipped(1);
                _heldWeapon = _pendingWeapon = null;
                _weaponAfterReload = false;
                ReleaseSecondary();
                Core.Flags &= ~CharacterFlags.Blocking;
                return 1;
            case GameMessages.EquipmentChanged:
                Equip();
                return 1;
            case GameMessages.GroundPickup when message.Data is RpgItem groundItem:
                // ReviewV12 H12-2: a body lying on an item takes nothing, or a potion heals a dead hero.
                return IsDead ? 0 : TakeGroundItem(groundItem, message.Sender);
            default:
                return base.OnMessage(message);
        }
    }

    // An NPC or a player slot without a client (1014BC60): its input is not a client's.
    private int _aiControlTick = -1, _aiControlWorld = -1;
    private bool IsAiControlled =>
        (Core.Flags & CharacterFlags.AiControlled) != 0 || State.PlayerNumber < 0 || State.PlayerNumber >= World.Players.Count || World.Players[State.PlayerNumber] is not { Client: >= 0 };

    public override bool UsesClientControlFrames => !IsAiControlled;

    // The frame of this refresh: a player's with a client from its slot — no records this tick,
    // no physics —, none for an NPC and a bot.
    /// <summary>Диагностика полного такта: наблюдение или замена кадра ИИ перед общей физикой.</summary>
    public Func<ControlFrame, ControlFrame>? AiControlFrame { get; set; }

    private void SetFlag(ObjectFlags flag, bool on) => Core.Flags = on ? Core.Flags | flag : Core.Flags & ~flag;

}

/// <summary>
/// The server as the shared character code sees it (<see cref="ICharacterSide"/>): the world's
/// physics and objects, its side effects — voice lines, damage by message, the game object's look
/// at a player's records (0x81), the world's random numbers — one per world.
/// </summary>
internal sealed class ServerCharacterSide(ServerWorld world) : ICharacterSide
{
    public PhysicsWorld Physics => world.Physics;

    public bool IsServer => true;

    public bool IsPredicting => false;

    public bool CheatsAllowed(int index) => world.PlayerOfObject(index) is { Cheats: true };

    public bool Exists(int index) => world[index] is { IsDestroyed: false };

    public ref ObjectCore Core(int index) => ref world[index]!.Core;

    public CollisionFlags IntersectNotify(int index) => world[index]?.IntersectNotify ?? CollisionFlags.None;

    public bool GameTakes(int character, in ControlRecord record) =>
        world[character] is CharacterObject player
        && world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.PlayerControl, player.PlayerNumber, character, character, Data: record)) != 0;

    public bool CharacterTakes(int character, in ControlRecord record) =>
        world[character] is CharacterObject body && body.ProcessControl(record);

    public void Dialogue(int character, int line) => (world[character] as CharacterObject)?.PlayDialogue(line);

    public void Damage(int character, int damage, DamageType type, Vector3? point) =>
        world.Send(character, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(unchecked((ushort)damage), type) { Point = point }));

    public int Random(int count) => world.Random(count);

    public int Send(int target, in ObjectMessage message) => world.Send(target, message);
}
